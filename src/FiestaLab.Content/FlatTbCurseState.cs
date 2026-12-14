namespace FiestaLab.Content;

public readonly record struct ActiveTbCurse(int StateId,int StateIndex,uint Strength,int TbDelta,
    long StartedAt,long ExpiresAt);
public enum TbCurseApplyKind { NoProc, Applied, Renewed, WeakerIgnored, UnsupportedConflict }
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

    // Caller owns the RNG and attack eligibility. Report expiry even if an
    // impact at that same tick immediately reapplies the effect.
    public TbCurseTransition TryApply(FlatTbCurseProfile profile,int roll,long now)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateTick(now);
        bool proc=profile.ShouldProc(roll);
        long end=proc ? checked(now+profile.NeutralDurationTicks) : now;
        var expired=Advance(now);
        if(!proc) return new(TbCurseApplyKind.NoProc,expired,Active);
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
            profile.TbDelta,now,end);
        return new(renewal ? TbCurseApplyKind.Renewed : TbCurseApplyKind.Applied,expired,Active);
    }
}
