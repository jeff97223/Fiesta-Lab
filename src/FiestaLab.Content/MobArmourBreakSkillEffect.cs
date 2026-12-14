using FiestaLab.EmuZone;

namespace FiestaLab.Content;

// Ordinary RedSlash ranks. Native action 73 subtracts from AbnormalState.Plus.AC.
// KeepTimePower=1 permits empowerment; unempowered smo_SkillBlast uses the
// explicit SubAbState duration. No empowerment or set bonus is modelled here.
public sealed record MobArmourBreakSkillEffect(int StateId,int StateIndex,int SubDispelIndex,
    uint Strength,int TriggerPermille,int Reduction,int DurationTenths)
{
    public static MobArmourBreakSkillEffect? Resolve(AbnormalStateCatalog catalog,string name,uint strength,int proc)
    {
        if(name!="StaRedSlash"||strength is <1 or >39||proc is <1 or >1000)return null;
        var p=catalog.Resolve(name,strength);
        if(p is null||p.State.Id!=1||p.State.StateIndex!=1||p.State.Duplicate!=0||
            p.State.KeepTimeRatio!=0||p.State.KeepTimePower!=1||p.State.DispelIndex!=4||
            p.State.SubDispelIndex!=4||p.State.MainState!="-"||p.State.PartyRange!=0||
            p.State.PartyEnchantNumber!=0||p.State.PartyStates.Any(x=>x!="-")||
            p.SubState.Type!=45||p.SubState.SubType!=1||p.SubState.Actions.Count!=4)return null;
        var a=p.SubState.Actions.Where(x=>x!=default).ToArray();
        uint ms=p.SubState.KeepTimeMs;
        if(a.Length!=1||a[0].Index!=73||a[0].Argument is <1 or >int.MaxValue||
            ms is <100 or >60000||ms%100!=0)return null;
        return new(p.State.Id,p.State.StateIndex,p.State.SubDispelIndex,strength,proc,
            (int)a[0].Argument,(int)(ms/100));
    }

    public bool ShouldProc(int roll)
    {
        if(roll is <0 or >=1000)throw new ArgumentOutOfRangeException(nameof(roll));
        return roll<TriggerPermille;
    }
}

public readonly record struct ActiveMobArmourBreak(int StateIndex,uint Strength,int Reduction,long StartedAt,long ExpiresAt)
{
    public static ActiveMobArmourBreak? Apply(ActiveMobArmourBreak? previous,MobArmourBreakSkillEffect effect,int now)
    {
        if(now<0)throw new ArgumentOutOfRangeException(nameof(now));
        if(previous is {} active&&now<active.ExpiresAt&&
            (active.StateIndex!=effect.StateIndex||active.Strength>effect.Strength))return null;
        return new(effect.StateIndex,effect.Strength,effect.Reduction,now,(long)now+effect.DurationTenths);
    }
    public PhysicalDefenseProfile Project(PhysicalDefenseProfile basis)
        // For this plain mob slice only, raw AC below zero produces the
        // same native roe_AC floor (1) as zero. Never mutate the definition.
        =>basis with {Armour=(int)Math.Max(0L,(long)basis.Armour-Reduction)};
}
