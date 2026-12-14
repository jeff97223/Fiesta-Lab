using FiestaLab.Core;

namespace FiestaLab.Content;

// The reviewed native BoneArrow and PuryImpact families. Only action 26 (tick interval)
// and action 27 (nonlethal fixed DOT damage) are executable in this slice.
public sealed class MobBleedSkillEffect
{
    public int StateId {get;}
    public int StateIndex {get;}
    public int SubDispelIndex {get;}
    public uint Strength {get;}
    public int TriggerPermille {get;}
    public int DamagePerTick {get;}
    public int IntervalTenths {get;}
    public int DurationTenths {get;}

    private MobBleedSkillEffect(AbnormalStateProfile profile,int proc,int damage,int interval,int duration)
    {
        StateId=profile.State.Id;StateIndex=profile.State.StateIndex;
        SubDispelIndex=profile.State.SubDispelIndex;Strength=profile.SubState.Strength;
        TriggerPermille=proc;DamagePerTick=damage;IntervalTenths=interval;DurationTenths=duration;
    }

    public static MobBleedSkillEffect? Resolve(AbnormalStateCatalog catalog,string name,uint strength,int proc)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        bool poison=name=="StaPuryImpactStun";
        if((name!="StaBoneArrow"&&!poison)||strength is <1 or >39||proc is <1 or >1000)return null;
        var p=catalog.Resolve(name,strength);
        if(p is null||p.State.Id!=(poison?201:205)||p.State.StateIndex!=(poison?51:55)||p.State.Duplicate!=0||
            p.State.KeepTimeRatio!=0||p.State.KeepTimePower!=0||p.State.DispelIndex!=4||
            p.State.SubDispelIndex!=4||p.State.MainState!="-"||p.State.PartyRange!=0||
            p.State.PartyEnchantNumber!=0||p.State.PartyStates.Any(s=>s!="-")||
            p.SubState.Type!=(poison?33:22)||p.SubState.SubType!=1||p.SubState.Actions.Count!=4)return null;
        var a=p.SubState.Actions.Where(a=>a!=default).ToArray();
        if(a.Length!=2||a.Count(x=>x.Index==26)!=1||a.Count(x=>x.Index==27)!=1)return null;
        uint interval=a.Single(x=>x.Index==26).Argument;
        uint damage=a.Single(x=>x.Index==27).Argument;
        uint ms=p.SubState.KeepTimeMs;
        // Exact data shape, explicit duration path of aeo_Set. No inferred
        // coefficients, lethal DOT variants or subsecond rounding.
        if(interval!=1000||damage is <1 or >ushort.MaxValue||ms is <1000 or >60000||ms%100!=0)return null;
        return new(p,proc,(int)damage,(int)(interval/100),(int)(ms/100));
    }

    public bool ShouldProc(int roll)
    {
        if(roll is <0 or >=1000)throw new ArgumentOutOfRangeException(nameof(roll));
        return roll<TriggerPermille;
    }
}

public readonly record struct ActiveMobBleed(int StateIndex,uint Strength,int DamagePerTick,long StartedAt,long ExpiresAt);

// One state instance for one target generation. Expiry is checked before a
// pulse. Native nextaction uses a strict comparison and advances one
// interval per routine, never a burst of missed pulses in one frame.
public sealed class MobBleedState
{
    private long nextAction;
    private int interval,lastAdvance=-1;
    public TargetIdentity Caster {get;private set;}
    public ActiveMobBleed? Active {get;private set;}
    public ActiveMobBleed? At(int nowTenths)=>Active is {} a&&nowTenths<a.ExpiresAt ? a : null;

    public bool TryApply(MobBleedSkillEffect profile,TargetIdentity caster,int nowTenths)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if(nowTenths<0||nowTenths<lastAdvance||caster.Handle==0||caster.Session<=0)
            throw new ArgumentException("Invalid bleed application");
        if(At(nowTenths) is {} previous&&(previous.StateIndex!=profile.StateIndex||previous.Strength>profile.Strength))return false;
        Caster=caster;interval=profile.IntervalTenths;lastAdvance=nowTenths;
        nextAction=nowTenths;
        Active=new(profile.StateIndex,profile.Strength,profile.DamagePerTick,nowTenths,
            (long)nowTenths+profile.DurationTenths);
        return true;
    }

    public int Advance(int nowTenths)
    {
        if(nowTenths<0||nowTenths<lastAdvance)throw new ArgumentException("Nonmonotonic bleed clock");
        // Repeated same-tick reads never consume a second pulse, even
        // following a gap.
        if(nowTenths==lastAdvance)return 0;
        lastAdvance=nowTenths;
        if(At(nowTenths) is not {} a){Active=null;return 0;}
        if(nowTenths<=nextAction)return 0;
        nextAction+=interval;
        return a.DamagePerTick;
    }
}
