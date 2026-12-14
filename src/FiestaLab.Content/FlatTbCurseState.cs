namespace FiestaLab.Content;

public readonly record struct ActiveTbCurse(int StateId,int StateIndex,uint Strength,int TbDelta,
    long StartedAt,long ExpiresAt,int SaveType);
// Native save records contain public ID, strength, elapsed and remaining time.
// Local DTO uses ticks, never a process-specific absolute deadline or a saved stat delta.
public readonly record struct SavedTbCurse(int StateId,uint Strength,long ElapsedTicks,long RemainingTicks);
public enum TbCurseApplyKind { NoProc, Applied, Renewed, WeakerIgnored, UnsupportedConflict, Resisted }
public readonly record struct TbCurseTransition(TbCurseApplyKind Kind,ActiveTbCurse? Expired,
    ActiveTbCurse? Active);

// Per-character, single-owner neutral CURSETB slot. Other abnormal states
// and cross-index priority rules are deliberately not interpreted here.
// No wall-clock reads, hidden random draws, cumulative stat mutation or I/O.
public sealed class FlatTbCurseState
{
    private long tick;
    public ActiveTbCurse? Active { get; private set; }
    public int TbDelta=>Active?.TbDelta??0;

    private void ValidateTick(long now)
    {
        if(now<tick) throw new ArgumentOutOfRangeException(nameof(now));
    }

    // Zone.c 7507–7523: expiry at or past the deadline clears the state.
    public ActiveTbCurse? Advance(long now)
    {
        ValidateTick(now);
        tick=now;
        if(Active is not {} state || now<state.ExpiresAt) return null;
        Active=null;
        return state;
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
        result.Active=new ActiveTbCurse(profile.StateId,profile.StateIndex,profile.Strength,
            profile.TbDelta,now-data.ElapsedTicks,checked(now+data.RemainingTicks),profile.SaveType);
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
        long end=proc&&!resisted ? checked(now+profile.NeutralDurationTicks) : now;
        var expired=Advance(now);
        if(!proc) return new(TbCurseApplyKind.NoProc,expired,Active);
        if(resisted)return new(TbCurseApplyKind.Resisted,expired,Active);
        bool renewal=Active.HasValue;
        if(Active is {} old)
        {
            // Zone.c 12456–12460 and 10379–10435: lookup by index;
            // weaker strength rejected, equal/stronger refreshes expiry.
            // Other indices of the same subtype require native priority data.
            if(old.StateIndex!=profile.StateIndex || old.StateId!=profile.StateId)
                return new(TbCurseApplyKind.UnsupportedConflict,expired,Active);
            if(profile.Strength<old.Strength)
                return new(TbCurseApplyKind.WeakerIgnored,expired,Active);
        }
        Active=new ActiveTbCurse(profile.StateId,profile.StateIndex,profile.Strength,
            profile.TbDelta,now,end,profile.SaveType);
        return new(renewal ? TbCurseApplyKind.Renewed : TbCurseApplyKind.Applied,expired,Active);
    }
}
