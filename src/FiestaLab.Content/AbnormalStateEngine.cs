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
    public AbnormalStateAction? ForcedAction=>SubState.Actions.Where(a=>a.Index is 49 or 79 or 109)
        .Select(a=>(AbnormalStateAction?)a).FirstOrDefault();
    public int IntervalTenths=>Argument(26)/100;
    public int DamagePerTick=>Argument(27);
    public int LethalDamagePerTick=>Argument(67);
    // Native HP/SP recovery actors (Zone.c 7754–7935); action 30 is
    // interpreted by Type, not as damage or a stat modifier.
    public int HealHpPerTick=>SubState.Type is 29 or 66?Argument(30)-Argument(82):0;
    public int HealHpRate=>SubState.Type==29&&HealHpPerTick==0?Argument(47):0;
    public int HealSpPerTick=>SubState.Type is 41 or 66?Argument(30):0;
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
    // Positive parameter and recovery capabilities; negative stat, slow and
    // damage actors must never be treated as friendly buffs.
    public bool IsBeneficial=>PlayerTarget&&SubState.Actions.Where(a=>a!=default).All(a=>
        a.Index is 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 20 or 37 or 39 or 46 or 119||
        (SubState.Type is 29 or 41 or 66&&a.Index is 26 or 30 or 47 or 82));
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
        // Ordinary stun / ground-strike actor: the two flag actions have zero
        // arguments. Mesmerize (SubDispelIndex 9) is not inferred from them;
        // its separate hit/release lifecycle needs its own implementation.
        bool stun=(p.SubState.Type is 21 or 96)&&p.State.SubDispelIndex!=9&&actions.Length==2&&
            actions.Any(a=>a.Index==19&&a.Argument==0)&&actions.Any(a=>a.Index==25&&a.Argument==0);
        // ReinforcedMove requires an actual trusted source at application.
        // Transient travel is deliberately excluded from snapshot restoration.
        bool reinforced=(p.SubState.Type is 67 or 68)&&
            actions.Length==1&&actions[0].Index is 49 or 79 or 109;
        foreach(var a in actions)
        {
            // Validate native argument representation, not the originating skill.
            bool supported=a.Index switch
            {
                // Zone.c 8420–8445 / 8496: Type 21/96 switches the
                // movement restriction to cannotmove_stun, 25 sets
                // cannotattack. Ordinary entangle (23) is movement-only.
                19=>stun||p.SubState.Type==23&&a.Argument==0&&actions.Length==1,
                25=>stun,
                49 or 79 or 109=>reinforced&&a.Argument is >0 and <=ushort.MaxValue&&
                    (long)a.Argument*1000/p.SubState.KeepTimeMs is >=1 and <=ushort.MaxValue,
                20=>(p.SubState.Type is 19 or 38)&&a.Argument is >0 and <=int.MaxValue,
                21=>a.Argument<=9000,
                26=>a.Argument is >=100 and <=int.MaxValue,
                27=>a.Argument is >=1 and <=ushort.MaxValue,
                67=>!playerTarget&&a.Argument is >=1 and <=ushort.MaxValue,
                30=>playerTarget&&(p.SubState.Type is 29 or 41 or 66)&&a.Argument<=int.MaxValue,
                47=>playerTarget&&p.SubState.Type==29&&a.Argument<=1000,
                82=>playerTarget&&(p.SubState.Type is 29 or 66)&&a.Argument<=int.MaxValue,
                // Native parameter-only actor families (SubState enum).
                // Other actor types can have independent behaviours and must
                // not become executable merely because their actions fit.
                1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 37 or 39 or 46 or 119
                    =>playerTarget&&(p.SubState.Type is >=0 and <=15 or 38 or 56 or 111)&&a.Argument<=ushort.MaxValue,
                73 or 86=>a.Argument<=int.MaxValue,
                90=>playerTarget&&a.Argument<=int.MaxValue,
                88=>a.Argument<=1000,
                _=>false
            };
            if(!supported)return null;
        }
        bool dot=actions.Any(a=>a.Index is 27 or 67);
        if(actions.Where(a=>a.Index is 27 or 67).Sum(a=>(long)a.Argument)>ushort.MaxValue)return null;
        bool heal=p.SubState.Type is 29 or 41 or 66;
        if(heal)
        {
            // Do not admit mixed actors whose other effects have not been implemented.
            if(!playerTarget||actions.Any(a=>a.Index is not (26 or 30 or 47 or 82)))return null;
            long amount=actions.Where(a=>a.Index==30).Sum(a=>(long)a.Argument);
            long minus=actions.Where(a=>a.Index==82).Sum(a=>(long)a.Argument);
            long rate=actions.Where(a=>a.Index==47).Sum(a=>(long)a.Argument);
            if(minus>amount||(amount==0&&rate==0)||p.SubState.Type==66&&amount==0||
                p.SubState.Type==29&&amount==minus&&rate==0)return null;
        }
        if((dot||heal)!=actions.Any(a=>a.Index==26))return null;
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
    public int HealHp {get;init;}
    public int HealHpRate {get;init;}
    public int HealSp {get;init;}
    public int ResolveHpRecovery(int maxHp)=>HealHp>0?HealHp:(int)((long)maxHp*HealHpRate/1000);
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
    // Entries and profiles are immutable. A transaction can preflight native
    // replacement/promotion and preserve periodic deadlines without touching
    // the live registry or reapplying a previously saved state.
    internal AbnormalStateEngine Copy()
    {
        var next=new AbnormalStateEngine{lastTick=lastTick};
        foreach(var pair in active)next.active.Add(pair.Key,pair.Value);
        return next;
    }
    public IReadOnlyList<ActiveAbnormalState> At(long now)=>active.Values.Where(e=>now<e.State.ExpiresAt)
        .OrderBy(e=>e.State.StateIndex).Select(e=>e.State).ToArray();
    internal int RemoveBySkill(SkillStateRemoval removal,long now)
    {
        var matches=active.Values.Select(e=>e.State).Where(s=>now<s.ExpiresAt&&removal.Matches(s.Profile.Definition))
            .OrderBy(s=>s.StartedAt).ThenBy(s=>s.StateIndex);
        var indices=(removal.All?matches:matches.Take(1)).Select(s=>s.StateIndex).ToArray();
        foreach(int id in indices)active.Remove(id);
        return indices.Length;
    }
    public AbnormalParameterLayers ParameterLayersAt(long now)=>AbnormalParameterLayers.FromStates(At(now));

    // The native parameter rate starts at 1000, with additive contributions.
    // NOMOVE is a presence flag: its original argument is normally zero.
    public int MovementRateAt(long now)=>(int)Math.Clamp(1000L+Sum(20,now)-Sum(88,now),0L,int.MaxValue);
    // Client AbStateInfectee::Affect (Fiesta2.bin.c 451477–451484):
    // both reinforced types block ordinary movement; type 67 also blocks
    // attack for its state lifetime. Entangle remains a separate flag.
    public bool EntangleRestrictedAt(long now)=>active.Values.Any(e=>now<e.State.ExpiresAt&&
        e.State.Profile.SubState.Type==23&&e.State.Profile.SubState.Actions.Any(a=>a.Index==19));
    public bool MovementRestrictedAt(long now)=>active.Values.Any(e=>now<e.State.ExpiresAt&&
        (e.State.Profile.SubState.Actions.Any(a=>a.Index==19)||e.State.Profile.ForcedAction.HasValue));
    public bool AttackRestrictedAt(long now)=>active.Values.Any(e=>now<e.State.ExpiresAt&&
        (e.State.Profile.SubState.Actions.Any(a=>a.Index==25)||e.State.Profile.SubState.Type==67&&e.State.Profile.ForcedAction.HasValue));
    public int Sum(int action,long now)=>(int)Math.Min(int.MaxValue,
        active.Values.Where(e=>now<e.State.ExpiresAt).Sum(e=>(long)e.State.Argument(action)));
    public bool TryApply(AbnormalEffectProfile profile,TargetIdentity caster,long now,uint extraKeepTimeMs=0,long? durationOverrideTenths=null,bool nativeDefaultDuration=false,int passiveBuffRate=0)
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
        // Zone.c 39143–39214: group 99 increases the skill duration
        // after adding the nT1 empowerment, with a different rounding path
        // at one hour. Work on the actual (possibly promoted) state's base.
        if(passiveBuffRate!=0)
        {
            long baseMs=(long)profile.KeepTimeMs+extraKeepTimeMs;
            long added=baseMs<3_600_000?baseMs*passiveBuffRate/1000:baseMs/1000*passiveBuffRate;
            duration=checked((uint)(baseMs+added));
        }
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
            return !e.State.Profile.ForcedAction.HasValue&&policy.Keeps(reason)&&(alive||policy.Death);
        }).Select(e=>new SavedAbnormalState(e.State.Profile.StateId,e.State.Strength,now-e.State.StartedAt,
            e.State.ExpiresAt-now,Math.Max(0,e.NextAction-now))).ToArray();
    }
    public void Retain(long now,AbnormalStateSavePolicies policies,AbnormalStateSaveReason reason)
    {
        foreach(var (index,e) in active.ToArray())
            if(now>=e.State.ExpiresAt||e.State.Profile.ForcedAction.HasValue||!(policies.Find(e.State.Profile.Definition.SaveType)??throw new InvalidDataException("Unknown abnormal save policy")).Keeps(reason))active.Remove(index);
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
            if(profile.ForcedAction.HasValue||!policy.Logoff||(!alive&&!policy.Death))continue;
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
            var profile=e.State.Profile;
            if((profile.DamagePerTick==0&&profile.LethalDamagePerTick==0&&profile.HealHpPerTick==0&&
                profile.HealHpRate==0&&profile.HealSpPerTick==0)||now<=e.NextAction)continue;
            active[index]=e with {NextAction=e.NextAction+profile.IntervalTenths};
            pulses.Add(new(index,e.State.Caster,profile.DamagePerTick)
                {LethalDamage=profile.LethalDamagePerTick,HealHp=profile.HealHpPerTick,
                 HealHpRate=profile.HealHpRate,HealSp=profile.HealSpPerTick});
        }
        return pulses;
    }
}
