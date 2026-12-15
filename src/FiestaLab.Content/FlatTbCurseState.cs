namespace FiestaLab.Content;

public readonly record struct ActiveTbCurse(int StateId,int StateIndex,uint Strength,int TbDelta,
    long StartedAt,long ExpiresAt,int SaveType);
// Native save records contain public ID, strength, elapsed and remaining time.
// Local DTO uses ticks, never a process-specific absolute deadline or a saved stat delta.
public readonly record struct SavedTbCurse(int StateId,uint Strength,long ElapsedTicks,long RemainingTicks);
public enum TbCurseApplyKind { NoProc, Applied, Renewed, WeakerIgnored, UnsupportedConflict, Resisted }
public readonly record struct TbCurseTransition(TbCurseApplyKind Kind,ActiveTbCurse? Expired,
    ActiveTbCurse? Active);

// Compatibility projection for the existing player CURSETB producer and save format.
// The active state itself is owned by the shared abnormal-state registry.
public sealed class FlatTbCurseState
{
    private long tick;
    private readonly AbnormalStateEngine registry=new();
    public ActiveTbCurse? Active
    {
        get
        {
            var states=registry.At(tick);
            if(states.Count==0)return null;
            var state=states.Single();
            return new(state.Profile.StateId,state.StateIndex,state.Strength,-state.Argument(90),
                state.StartedAt,state.ExpiresAt,state.Profile.Definition.SaveType);
        }
    }
    public int TbDelta=>-registry.Sum(90,tick);

    private void ValidateTick(long now)
    {
        if(now<tick) throw new ArgumentOutOfRangeException(nameof(now));
    }

    // Zone.c 7507–7523: expiry at or past the deadline clears the state.
    public ActiveTbCurse? Advance(long now)
    {
        ValidateTick(now);
        var previous=Active;
        tick=now;
        _=registry.Advance(now);
        return previous is {} state&&now>=state.ExpiresAt?state:null;
    }

    // Side-effect-free capture: only a live state allowed by the original save
    // policy is serializable. Missing policy data must not silently erase it.
    public SavedTbCurse? Capture(long now,AbnormalStateSavePolicies policies,AbnormalStateSaveReason reason)
    {
        ValidateTick(now);
        ArgumentNullException.ThrowIfNull(policies);
        if(Active is not {} state || now>=state.ExpiresAt) return null;
        var policy=policies.Find(state.SaveType) ??
            throw new InvalidDataException("Unknown abnormal state save policy");
        return policy.Keeps(reason)
            ? new SavedTbCurse(state.StateId,state.Strength,now-state.StartedAt,state.ExpiresAt-now)
            : null;
    }

    // The local world clock may restart at zero. Preserve elapsed and
    // remaining simulation time; no wall-clock or re-roll during restore.
    public static FlatTbCurseState Restore(SavedTbCurse? saved,long now,
        AbnormalStateCatalog catalog,AbnormalStateSavePolicies policies,AbnormalStateSaveReason reason)
    {
        if(now<0) throw new ArgumentOutOfRangeException(nameof(now));
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(policies);
        var result=new FlatTbCurseState{tick=now};
        if(saved is not {} data) return result;
        // Upper bound follows the uint millisecond source duration, rounded to seconds.
        const long maxDuration=42_949_680;
        if(data.ElapsedTicks<0 || data.RemainingTicks<=0 ||
            data.ElapsedTicks>maxDuration || data.RemainingTicks>maxDuration-data.ElapsedTicks)
            throw new InvalidDataException("Invalid saved curse duration");
        var profile=FlatTbCurseProfile.ResolveSaved(catalog,data.StateId,data.Strength) ??
            throw new InvalidDataException("Unknown or unsupported saved curse");
        var policy=policies.Find(profile.SaveType) ??
            throw new InvalidDataException("Unknown abnormal state save policy");
        if(!policy.Keeps(reason)) return result;
        result.registry.RestoreState(profile.Effect,default,now,data.ElapsedTicks,data.RemainingTicks);
        return result;
    }

    // Caller owns the RNG and attack eligibility. Report expiry even if an
    // impact at that same tick immediately reapplies the effect.
    public TbCurseTransition TryApply(FlatTbCurseProfile profile,int roll,long now,Func<bool>? resist=null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateTick(now);
        bool proc=profile.ShouldProc(roll);
        // Resistance is a separate draw after a successful proc. The
        // ordinary mob SwingDamage path deliberately supplies no gate.
        bool resisted=proc&&(resist?.Invoke()??false);
        // Preflight the deadline before advancing/expiring the existing state.
        if(proc&&!resisted)_=checked(now+profile.NeutralDurationTicks);
        var expired=Advance(now);
        if(!proc) return new(TbCurseApplyKind.NoProc,expired,Active);
        if(resisted)return new(TbCurseApplyKind.Resisted,expired,Active);
        bool renewal=Active.HasValue;
        if(!registry.TryApply(profile.Effect,default,now,durationOverrideTenths:profile.NeutralDurationTicks))
            return new(TbCurseApplyKind.WeakerIgnored,expired,Active);
        return new(renewal ? TbCurseApplyKind.Renewed : TbCurseApplyKind.Applied,expired,Active);
    }
}
