using FiestaLab.Core;

namespace FiestaLab.Content;

// The executable action registry is independent of skill names, state names,
// public IDs, class and rank. Action 73 is AC; 86 is the separate native MR action.
public sealed record AbnormalEffectProfile(AbnormalStateDefinition Definition,
    AbnormalSubStateDefinition SubState,int TriggerPermille,AbnormalStateCatalog Catalog)
{
    public int StateId=>Definition.Id;
    public int StateIndex=>Definition.StateIndex;
    public int SubDispelIndex=>Definition.SubDispelIndex;
    public uint Strength=>SubState.Strength;
    public uint KeepTimeMs=>SubState.KeepTimeMs;
    public int DurationTenths=>Duration(KeepTimeMs);
    public int Argument(int action)=>(int)SubState.Actions.Where(a=>a.Index==action).Sum(a=>(long)a.Argument);
    public int IntervalTenths=>Argument(26)/100;
    public int DamagePerTick=>Argument(27);
    public int LethalDamagePerTick=>Argument(67);
    public static int Duration(uint ms)=>(int)(ms<=60000?(long)ms/100:ms/1000L*10);
    // Zone.c aeo_Set: the zero explicit-duration branch adds 999 ms before
    // choosing tenths (<= 60000 ms) or whole seconds. Use the promoted row.
    public static int NativeDefaultDuration(uint ms)
    {
        long adjusted=(long)ms+999;
        return (int)(adjusted<=60000?adjusted/100:adjusted/1000*10);
    }
    public bool ShouldProc(int roll)
    {
        if(roll is <0 or >=1000)throw new ArgumentOutOfRangeException(nameof(roll));
        return roll<TriggerPermille;
    }

    public bool PlayerTarget {get;init;}
    public static AbnormalEffectProfile? Resolve(AbnormalStateCatalog catalog,string name,uint strength,int proc,bool playerTarget=false)
    {
        if(strength is <1 or >39||proc is <0 or >1000)return null;
        var p=catalog.Resolve(name,strength);
        if(p is null||p.State.StateIndex is <0 or >=0x318||p.State.Duplicate is <0 or >39||
            p.State.KeepTimeRatio!=0||p.State.KeepTimePower is <0 or >1||
            p.State.PartyRange!=0||p.State.PartyEnchantNumber!=0||
            p.State.MainState!="-"||p.State.PartyStates.Any(x=>x!="-")||
            p.SubState.KeepTimeMs<100||p.SubState.Actions.Count!=4)return null;
        var actions=p.SubState.Actions.Where(a=>a!=default).ToArray();
        if(actions.Length==0||actions.Select(a=>a.Index).Distinct().Count()!=actions.Length)return null;
        foreach(var a in actions)
        {
            // Validate native argument representation, not the originating skill.
            bool supported=a.Index switch
            {
                21=>a.Argument<=9000,
                26=>a.Argument is >=100 and <=int.MaxValue,
                27=>a.Argument is >=1 and <=ushort.MaxValue,
                67=>!playerTarget&&a.Argument is >=1 and <=ushort.MaxValue,
                73 or 86=>a.Argument<=int.MaxValue,
                90=>playerTarget&&a.Argument<=int.MaxValue,
                88=>a.Argument<=1000,
                _=>false
            };
            if(!supported)return null;
        }
        bool dot=actions.Any(a=>a.Index is 27 or 67);
        if(actions.Where(a=>a.Index is 27 or 67).Sum(a=>(long)a.Argument)>ushort.MaxValue)return null;
        if(dot!=actions.Any(a=>a.Index==26))return null;
        // The native Poison actor handles these periodic state types.
        if(dot&&p.SubState.Type is not (22 or 27 or 33 or 34 or 83 or 84))return null;
        return new(p.State,p.SubState,proc,catalog){PlayerTarget=playerTarget};
    }
}

public readonly record struct ActiveAbnormalState(AbnormalEffectProfile Profile,TargetIdentity Caster,
    long StartedAt,long ExpiresAt)
{
    public int StateIndex=>Profile.StateIndex;
    public uint Strength=>Profile.Strength;
    public int Argument(int action)=>Profile.Argument(action);
}
public readonly record struct AbnormalPulse(int StateIndex,TargetIdentity Caster,int Damage)
{
    public int LethalDamage {get;init;}
}
public readonly record struct SavedAbnormalState(int StateId,uint Strength,long ElapsedTicks,long RemainingTicks,long NextPulseTicks)
{
    public bool IsValid=>StateId>=0&&Strength is >=1 and <=39&&ElapsedTicks>=0&&ElapsedTicks<=42_949_680&&RemainingTicks>0&&RemainingTicks<=42_949_680-ElapsedTicks&&NextPulseTicks>=0&&NextPulseTicks<=42_949_680;
}

// One registry per actor incarnation, no skill-specific storage. The owner
// supplies the serial simulation clock and executes the returned pulses.
public sealed class AbnormalStateEngine
{
    private sealed record Entry(ActiveAbnormalState State,long NextAction);
    private readonly Dictionary<int,Entry> active=new();
    private long lastTick=-1;
    public IReadOnlyList<ActiveAbnormalState> At(long now)=>active.Values.Where(e=>now<e.State.ExpiresAt)
        .OrderBy(e=>e.State.StateIndex).Select(e=>e.State).ToArray();
    public int Sum(int action,long now)=>(int)Math.Min(int.MaxValue,
        active.Values.Where(e=>now<e.State.ExpiresAt).Sum(e=>(long)e.State.Argument(action)));
    public bool TryApply(AbnormalEffectProfile profile,TargetIdentity caster,long now,uint extraKeepTimeMs=0,long? durationOverrideTenths=null,bool nativeDefaultDuration=false)
    {
        if(now<0||now<lastTick)throw new ArgumentException("Nonmonotonic abnormal state clock");
        if(nativeDefaultDuration&&durationOverrideTenths.HasValue)throw new ArgumentException("Conflicting abnormal state duration sources");
        int? replacedIndex=null;
        var previous=active.GetValueOrDefault(profile.StateIndex);
        if(previous is not null&&now<previous.State.ExpiresAt)
        {
            if(profile.Definition.Duplicate>0)
            {
                uint strength=Math.Min((uint)profile.Definition.Duplicate,Math.Max(profile.Strength,previous.State.Strength+1));
                var promoted=AbnormalEffectProfile.Resolve(profile.Catalog,profile.Definition.Name,strength,profile.TriggerPermille,profile.PlayerTarget);
                if(promoted is null)return false;
                profile=promoted;
            }
            if(previous.State.Strength>profile.Strength)return false;
        }
        else if(profile.SubState.Type!=38)
        {
            // Zone.c bp_AbStateChange: same Type/SubType, compare four action
            // slots in order; an unmatched action means no relationship.
            foreach(var e in active.Values.Where(e=>now<e.State.ExpiresAt).OrderBy(e=>e.State.StateIndex))
            {
                var old=e.State.Profile;
                if(old.SubState.Type!=profile.SubState.Type||old.SubState.SubType!=profile.SubState.SubType)continue;
                int relation=Compare(old.SubState.Actions,profile.SubState.Actions);
                if(relation<0)return false;
                if(relation>0){replacedIndex=old.StateIndex;break;}
                break;
            }
        }
        uint duration=checked(profile.KeepTimeMs+(profile.Definition.KeepTimePower!=0?extraKeepTimeMs:0));
        long ticks=durationOverrideTenths??(nativeDefaultDuration?AbnormalEffectProfile.NativeDefaultDuration(duration):AbnormalEffectProfile.Duration(duration));
        if(ticks<=0)throw new ArgumentOutOfRangeException(nameof(durationOverrideTenths));
        long expires=checked(now+ticks);
        if(replacedIndex is int index)active.Remove(index);
        active[profile.StateIndex]=new(new(profile,caster,now,expires),now);
        return true;
    }

    // Rehydrate an already validated saved state without a new proc or duration roll.
    internal void RestoreState(AbnormalEffectProfile profile,TargetIdentity caster,long now,long elapsed,long remaining)
    {
        if(now<0||now<lastTick||elapsed<0||remaining<=0)throw new ArgumentException("Invalid saved state clock");
        lastTick=now;
        active.Add(profile.StateIndex,new(new(profile,caster,checked(now-elapsed),checked(now+remaining)),now));
    }

    public IReadOnlyList<SavedAbnormalState> Capture(long now,AbnormalStateSavePolicies policies,AbnormalStateSaveReason reason,bool alive=true)
    {
        return active.Values.Where(e=>now<e.State.ExpiresAt).OrderBy(e=>e.State.StateIndex).Where(e=>
        {
            var policy=policies.Find(e.State.Profile.Definition.SaveType)??throw new InvalidDataException("Unknown abnormal save policy");
            return policy.Keeps(reason)&&(alive||policy.Death);
        }).Select(e=>new SavedAbnormalState(e.State.Profile.StateId,e.State.Strength,now-e.State.StartedAt,
            e.State.ExpiresAt-now,Math.Max(0,e.NextAction-now))).ToArray();
    }
    public void Retain(long now,AbnormalStateSavePolicies policies,AbnormalStateSaveReason reason)
    {
        foreach(var (index,e) in active.ToArray())
            if(now>=e.State.ExpiresAt||!(policies.Find(e.State.Profile.Definition.SaveType)??throw new InvalidDataException("Unknown abnormal save policy")).Keeps(reason))active.Remove(index);
    }
    public static AbnormalStateEngine Restore(IEnumerable<SavedAbnormalState> records,long now,AbnormalStateCatalog catalog,AbnormalStateSavePolicies policies,bool alive)
    {
        var engine=new AbnormalStateEngine();
        foreach(var saved in records)
        {
            if(!saved.IsValid||catalog.FindById(saved.StateId) is not {} def)throw new InvalidDataException("Invalid persisted abnormal state");
            var profile=AbnormalEffectProfile.Resolve(catalog,def.Name,saved.Strength,0,true)??FlatTbCurseProfile.ResolveSaved(catalog,saved.StateId,saved.Strength)?.Effect;
            if(profile is null)throw new InvalidDataException("Unsupported persisted abnormal action");
            var policy=policies.Find(def.SaveType)??throw new InvalidDataException("Unknown abnormal save policy");
            if(!policy.Logoff||(!alive&&!policy.Death))continue;
            engine.RestoreState(profile,default,now,saved.ElapsedTicks,saved.RemainingTicks);
            var entry=engine.active[profile.StateIndex];
            engine.active[profile.StateIndex]=entry with {NextAction=checked(now+saved.NextPulseTicks)};
        }
        return engine;
    }

    private static int Compare(IReadOnlyList<AbnormalStateAction> old,IReadOnlyList<AbnormalStateAction> next)
    {
        bool positive=false;
        for(int i=0;i<4;i++)
        {
            if(old[i].Index!=next[i].Index)return 0;
            if(old[i].Argument!=next[i].Argument)return next[i].Argument>old[i].Argument?1:-1;
            positive|=old[i].Argument>0;
        }
        return positive?1:0;
    }

    public IReadOnlyList<AbnormalPulse> Advance(long now)
    {
        if(now<lastTick||now<0)throw new ArgumentException("Nonmonotonic abnormal state clock");
        if(now==lastTick)return Array.Empty<AbnormalPulse>();
        lastTick=now;
        List<AbnormalPulse> pulses=new();
        foreach(var (index,e) in active.OrderBy(p=>p.Key).ToArray())
        {
            if(now>=e.State.ExpiresAt){active.Remove(index);continue;}
            if((e.State.Profile.DamagePerTick==0&&e.State.Profile.LethalDamagePerTick==0)||now<=e.NextAction)continue;
            active[index]=e with {NextAction=e.NextAction+e.State.Profile.IntervalTenths};
            pulses.Add(new(index,e.State.Caster,e.State.Profile.DamagePerTick){LethalDamage=e.State.Profile.LethalDamagePerTick});
        }
        return pulses;
    }
}
