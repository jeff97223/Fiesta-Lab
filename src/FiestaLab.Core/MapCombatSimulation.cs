namespace FiestaLab.Core;

public readonly record struct MapMobHealth(int Hp, int MaxHp)
{
    public bool Alive => Hp > 0;
}
// Base solo XP and an optional typed item OR legacy synthetic token.
// The trusted host supplies the chosen reward; no retail probability claim.
// Immutable per-instance attributes are opaque to the map simulation.
// The owning content layer verifies the concrete class and eligibility.
public abstract record MapItemAttributes
{
    public abstract bool CanBeGroundItem {get;}
}
public readonly record struct MapItemReward(ushort ItemId, int Lot)
{
    public MapItemAttributes? Attributes {get;init;}
    public bool IsValid => ItemId != ushort.MaxValue && Lot > 0 &&
        (Attributes is null||Lot==1&&Attributes.CanBeGroundItem);
}
public readonly record struct MapMobReward(int Experience, bool DropToken)
{
    public MapItemReward? Item { get; init; }
    // Called exactly once on a lethal hit by the single map owner. A result may
    // contain zero or several independent drops, including identical item IDs.
    public Func<TargetIdentity, IReadOnlyList<MapItemReward>>? RollItems { get; init; }
}
// Native ItemInfoServer values are milliseconds. Zone converts with integer truncation.
public readonly record struct MapDropLifetime(uint LootingMs, uint VanishMs)
{
    public long ReleaseTenths => LootingMs / 100L;
    public long VanishTenths => VanishMs / 100L;
}
public readonly record struct MapLootDrop(long Id, int MobId, TargetIdentity Owner, PursuitPoint Position)
{
    public MapItemReward? Item { get; init; }
    // MobId == 0 denotes a player-originated drop; its source handle is Owner.Handle.
    public long? ReleaseAt { get; init; }
    public long? EraseAfter { get; init; }
    public bool IsPublic { get; init; }
    public bool CanLoot(TargetIdentity collector) => IsPublic || Owner == collector;
}
[Flags]
public enum SkillStatusOutcome { None=0, Applied=1, Resisted=2 }
public readonly record struct PlayerHitResult(int AppliedDamage, MapMobHealth Health, bool Killed)
{
    public IReadOnlyList<PlayerHitResult>? AdditionalSupportHits {get;init;}
    public TargetIdentity? SupportTarget {get;init;}
    public bool IsHealing {get;init;}
    public int RecoveredHp {get;init;}
    public int ExperienceAwarded { get; init; }
    public long? DropId { get; init; }
    public bool Missed { get; init; }
    public SkillStatusOutcome SkillStatus { get; init; }
    public ReinforcedMovement? ForcedMotion { get; init; }
    public ushort HpOrder { get; init; }
}
public readonly record struct MapMobTick(int MobId, MobStrikeTick Result);
public readonly record struct MobPeriodicHit(int MobId,int StateIndex,int AppliedDamage,MapMobHealth Health)
{
    public ushort HpOrder { get; init; }
    public TargetIdentity Caster {get;init;}
    public int ExperienceAwarded {get;init;}
    public long? DropId {get;init;}
    public bool LevelUp {get;init;}
}
public readonly record struct PlayerPeriodicHit(TargetIdentity Target,int StateIndex,int AppliedDamage,int Hp)
{
    public int RecoveredHp {get;init;}
    public int RecoveredSp {get;init;}
    public int Sp {get;init;}
}
public sealed record MapCombatTick(int MapId, int TimeTenths, int IndexBuilds, int IndexedPlayers,
    IReadOnlyList<MapMobTick> Mobs)
{
    public bool Sleeping { get; init; }
    // Null when no bounded navigation frame was executed (including sleeping maps).
    public MobPathFrameStats? PathFrame { get; init; }
    public IReadOnlyList<int> RespawnedMobIds { get; init; } = Array.Empty<int>();
    public IReadOnlyList<MobPeriodicHit> PeriodicHits { get; init; } = Array.Empty<MobPeriodicHit>();
    public IReadOnlyList<PlayerPeriodicHit> PlayerPeriodicHits {get;init;}=Array.Empty<PlayerPeriodicHit>();
}

// Single-owner simulation for one map. Callers own the clock and input ordering.
// A single immutable index is shared by all actors; impact checks use the live roster.
// Not wired to the persistent WorldDirectory or a network service.
public sealed class MapCombatSimulation
{
    private readonly SortedDictionary<int, (MobActor Actor, MobStrikeActor Strike, int Facing, MapMobHealth Health, MapMobReward Reward)> mobs = new();
    private readonly HashSet<MobActor> owned = new();
    private readonly Dictionary<int,int[]> familyByMob=new();

    // Trusted population owner. Each actor belongs to at most one local family.
    // Membership is by breeder handle and survives a coordinated replacement.
    public void LinkFamily(IReadOnlyList<int> members)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(members);
        var ids=members.ToArray();
        if(ids.Length==0||ids.Distinct().Count()!=ids.Length||
            ids.Any(id=>!mobs.TryGetValue(id,out var entry)||!entry.Health.Alive||familyByMob.ContainsKey(id)))
            throw new ArgumentException("Invalid family membership");
        foreach(int id in ids)familyByMob.Add(id,ids);
    }
    private void ObserveMobThreat(int mobId,TargetIdentity attacker,int damage,int ratePermille,int nowTenths)
    {
        mobs[mobId].Actor.ObserveDamage(attacker,damage,ratePermille,nowTenths);
        if(!familyByMob.TryGetValue(mobId,out var family))return;
        int points=(int)Math.Min(int.MaxValue,(long)damage*ratePermille/1000);
        int share=points>0?Math.Max(1,points/4):0;
        foreach(int id in family)
            if(id!=mobId&&mobs.TryGetValue(id,out var member)&&member.Health.Alive)
                member.Actor.ObserveFamilyThreat(attacker,share,nowTenths);
    }
    public IReadOnlyList<AggroEntry> MobHate(int id)=>mobs[id].Actor.Hate;
    // Fine pulses visit only live actors with an announced native leg.
    private readonly HashSet<int> fineTravellers=new();
    private bool fineClock;
    // The effect resolver runs inside the same map owner as the fine clock.
    public bool TryBeginMobReinforcedMovement(int id,ReinforcedMovement plan)
    {
        OutsideTick();
        if(!mobs.TryGetValue(id,out var entry)||!entry.Health.Alive||
            !entry.Actor.BeginReinforcedMovement(plan,fineClock))return false;
        if(fineClock)fineTravellers.Add(id);
        settledEmpty=false;
        return true;
    }
    public int ActiveFineMobCount=>fineTravellers.Count;
    public bool AdvanceMobMovement(int elapsedMilliseconds)
    {
        OutsideTick();
        if(elapsedMilliseconds is <0 or >250)throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds));
        if(elapsedMilliseconds==0||fineTravellers.Count==0)return false;
        bool ended=false;
        fineTravellers.RemoveWhere(id=>
        {
            if(!mobs.TryGetValue(id,out var entry)||!entry.Health.Alive)return true;
            if(entry.Actor.AdvanceFineTravel(navigation,elapsedMilliseconds))return false;
            ended=true;return true;
        });
        return ended;
    }
    private readonly Dictionary<long, MapLootDrop> drops = new();
    private long lastDropId;
    private readonly Func<ushort, MapDropLifetime>? itemLifetime;
    // Process only due events, even when mob simulation sleeps. Remove scheduled
    // events on pickup so long-lived deadlines cannot retain collected objects.
    private readonly SortedSet<(long Due, long Id, bool Erase)> dropEvents = new();
    private readonly IMobTargeting selector;
    private readonly IMapPlayerAttackResolver? playerAttacks;
    private readonly IMobNavigation navigation;
    private readonly Func<int, PursuitPoint, PursuitPoint, bool> visible;
    private readonly int bucketSize;
    private int lastTick = -1, lastEvent = -1;
    private bool running, settledEmpty;
    private readonly bool sleepEmptyMaps;
    public MapCombatRoster Roster { get; }
    public MobPathFrameStats LastPathFrame { get; private set; }
    public int MobCount => mobs.Count;
    public int DropCount => drops.Count;
    public int MapId => Roster.MapId;

    public MapCombatSimulation(int mapId, int bucketSize, IMobTargeting selector,
        IMobNavigation navigation, Func<int, PursuitPoint, PursuitPoint, bool> visible,
        IMapPlayerAttackResolver? playerAttacks = null, bool sleepEmptyMaps = false,
        Func<ushort, MapDropLifetime>? itemLifetime = null)
    {
        if (bucketSize is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(bucketSize));
        Roster = new(mapId);
        this.bucketSize = bucketSize;
        this.selector = selector ?? throw new ArgumentNullException(nameof(selector));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        this.visible = visible ?? throw new ArgumentNullException(nameof(visible));
        this.playerAttacks = playerAttacks;
        this.sleepEmptyMaps = sleepEmptyMaps;
        this.itemLifetime = itemLifetime;
    }
    private void OutsideTick()
    {
        if (running) throw new InvalidOperationException("Reentrant map operation");
    }
    private static void Facing(int facing)
    {
        if (facing is < 0 or >= 180) throw new ArgumentOutOfRangeException(nameof(facing));
    }
    public void AddMob(int id, MobActor actor, MobStrikeTiming timing, IMobStrikeDamage damage, int facing = 0, int maxHp = 100, MapMobReward reward = default, MobImpactPolicy impactPolicy = MobImpactPolicy.Revalidate)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(actor);
        Facing(facing);
        if (id <= 0 || maxHp <= 0 || reward.Experience < 0 || (reward.Item is { } item && (!item.IsValid || reward.DropToken || reward.RollItems is not null)) || (reward.DropToken && reward.RollItems is not null) || actor.MapId != MapId || mobs.ContainsKey(id) || owned.Contains(actor))
            throw new ArgumentException("Invalid or duplicate actor");
        var strike = new MobStrikeActor(actor, timing, damage, impactPolicy);
        mobs.Add(id, (actor, strike, facing, new(maxHp, maxHp), reward));
        owned.Add(actor);
        settledEmpty = false;
    }
    // Trusted owner: replace a dead actor with fresh runtime state, preserving reward and max HP.
    // Old drops are independent of the runtime handle and remain in the map.
    public void ReplaceDeadMob(int id, MobActor actor, MobStrikeTiming timing, IMobStrikeDamage damage, int facing = 0, MobImpactPolicy impactPolicy = MobImpactPolicy.Revalidate)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(actor);
        Facing(facing);
        var old = mobs[id];
        if (old.Health.Alive || actor.MapId != MapId || owned.Contains(actor))
            throw new ArgumentException("Replacement requires a dead mob and a fresh local actor");
        var strike = new MobStrikeActor(actor, timing, damage, impactPolicy);
        mobs[id] = (actor, strike, facing, new(old.Health.MaxHp, old.Health.MaxHp), old.Reward);
        fineTravellers.Remove(id);
        owned.Remove(old.Actor);
        owned.Add(actor);
        settledEmpty = false;
    }
    // Trusted map owner, outside a simulation tick. The next launch uses
    // this timing; existing hits and their deadlines remain committed.
    public bool SetMobStrikeTiming(int id,MobStrikeTiming timing)
    {
        OutsideTick();
        if(!mobs.TryGetValue(id,out var entry)||!entry.Health.Alive)return false;
        entry.Strike.SetTiming(timing);
        return true;
    }
    // A restriction blocks launches without changing target eligibility or
    // deleting committed impact deadlines.
    public bool SetMobAttackRestricted(int id,bool restricted)
    {
        OutsideTick();
        if(!mobs.TryGetValue(id,out var entry)||!entry.Health.Alive)return false;
        entry.Strike.SetAttackRestricted(restricted);
        settledEmpty=false;
        return true;
    }
    // Removal cancels future processing. A respawn must supply a fresh actor.
    public bool RemoveMob(int id)
    {
        OutsideTick();
        if (!mobs.Remove(id, out var entry)) return false;
        if(familyByMob.TryGetValue(id,out var family))foreach(int member in family)familyByMob.Remove(member);
        fineTravellers.Remove(id);
        owned.Remove(entry.Actor);
        settledEmpty = false;
        return true;
    }
    public void SetFacing(int id, int facing)
    {
        OutsideTick(); Facing(facing);
        var entry = mobs[id];
        mobs[id] = (entry.Actor, entry.Strike, facing, entry.Health, entry.Reward);
        settledEmpty = false;
    }
    // This registers a trusted incoming threat event, not damage to mob HP.
    public void ObserveDamage(int mobId, TargetIdentity attacker, int damage, int ratePermille, int nowTenths)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths < lastTick || nowTenths < lastEvent ||
            Roster.Find(attacker) is not TargetCandidate c || !c.Alive || !c.Eligible)
            throw new ArgumentException("Invalid threat event");
        var entry = mobs[mobId];
        if (!entry.Health.Alive) throw new ArgumentException("Dead mob cannot receive threat");
        ObserveMobThreat(mobId,attacker,damage,ratePermille,nowTenths);
        settledEmpty = false;
        lastEvent = nowTenths;
    }
    public MapMobHealth Health(int mobId) => mobs[mobId].Health;

    // TargetObject::to_SendInform uses the same native order as damage.
    // Null means absent/dead; zero is a valid WORD after wraparound.
    public ushort? ReserveTargetHpOrder(int mobId)
    {
        OutsideTick();
        return mobs.TryGetValue(mobId,out var entry)&&entry.Health.Alive ? entry.Actor.NextHpOrder() : null;
    }

    // Synchronous basic attack intent, on the owning map. Clock and identity must come
    // from the trusted host, not from client-supplied values.
    public PlayerAttackAttempt TryPlayerAttack(TargetIdentity attacker, int mobId, int nowTenths)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths < lastTick || nowTenths < lastEvent)
            return new(Outcome.Invalid, null);
        if (Roster.Find(attacker) is not TargetCandidate c || !c.Alive || !c.Eligible ||
            !mobs.TryGetValue(mobId, out var entry) || !entry.Health.Alive)
            return new(Outcome.Missing, null);
        if (playerAttacks is null || playerAttacks.Rules(attacker) is not PlayerAttackRules rules)
            return new(Outcome.Invalid, null);
        if (rules.Range is < 0 or > 1_000_000 || rules.CooldownTenths <= 0 || rules.ThreatRatePermille < 0)
            throw new InvalidOperationException("Invalid server attack rules");
        var position = entry.Actor.Position;
        long dx = (long)c.X - position.X, dy = (long)c.Y - position.Y;
        if (dx * dx + dy * dy > (long)rules.Range * rules.Range)
            return new(Outcome.OutOfRange, null);
        if (nowTenths < Roster.NextAttack(attacker))
            return new(Outcome.Cooldown, null);
        if (!visible(MapId, new(c.X, c.Y), position))
            return new(Outcome.Blocked, null);
        int damage = playerAttacks.Calculate(attacker, mobId);
        if (damage < 0) throw new InvalidOperationException("Negative resolver damage");
        long next = (long)nowTenths + rules.CooldownTenths;
        var hit = damage==0 ? new PlayerHitResult(0,entry.Health,false){Missed=true,HpOrder=entry.Actor.NextHpOrder()} :
            ApplyPlayerHit(mobId, attacker, damage, rules.ThreatRatePermille, nowTenths);
        Roster.SetNextAttack(attacker, next);
        lastEvent=nowTenths;
        return new(Outcome.Ok, hit);
    }

    // Same map-owned hit/reward path for an immediate skill; the caller owns its SP and per-skill/group cooldown.
    // A null damage result means the trusted skill resolver lacks required data; zero is a resolved miss.
    // Same serial map/attack clock as offensive skills. The target identity
    // includes its incarnation; a disconnected or recycled handle is invalid.
    public Outcome CheckPlayerSupport(TargetIdentity caster,TargetIdentity target,int now,int range,bool checkCooldown)
    {
        OutsideTick();
        if(now<0||now<lastTick||now<lastEvent||range is <0 or >1_000_000)return Outcome.Invalid;
        if(Roster.Find(caster) is not {} a||Roster.Find(target) is not {} b||
            !a.Alive||!a.Eligible||!b.Alive||!b.Eligible)return Outcome.Missing;
        long dx=(long)a.X-b.X,dy=(long)a.Y-b.Y;
        if(dx*dx+dy*dy>(long)range*range)return Outcome.OutOfRange;
        if(checkCooldown&&now<Roster.NextAttack(caster))return Outcome.Cooldown;
        return caster==target||visible(MapId,new(a.X,a.Y),new(b.X,b.Y))?Outcome.Ok:Outcome.Blocked;
    }

    public Outcome ReservePlayerSupport(TargetIdentity caster,TargetIdentity target,int now,int range,int swing)
    {
        var result=CheckPlayerSupport(caster,target,now,range,true);
        if(result!=Outcome.Ok)return result;
        if(swing<=0)return Outcome.Invalid;
        Roster.SetNextAttack(caster,(long)now+swing);lastEvent=now;
        return Outcome.Ok;
    }

    public int HealLivingPlayer(TargetIdentity target,int amount)
    {
        OutsideTick();
        if(amount<0||Roster.Find(target) is not {} p||!p.Alive||!p.Eligible)
            throw new InvalidOperationException("Invalid living heal target");
        var state=Roster.Capture(target);
        int healed=Math.Min(amount,state.MaxHp-state.Hp);
        if(healed>0)Roster.RestoreLivingHealth(target,state.Hp+healed);
        return healed;
    }

    // Field casts reserve one swing, independently of the number of targets.
    // The map owner supplies the reviewed attack-collision query, never client input.
    // Unknown collision data is not an open line.
    public Outcome CheckPlayerFieldSkill(TargetIdentity attacker,PursuitPoint center,int now,
        int range,Func<PursuitPoint,PursuitPoint,bool?> attackLine)
    {
        OutsideTick();
        if(now<0||now<lastTick||now<lastEvent||range is <0 or >1_000_000||
            center.X is <0 or >1_000_000||center.Y is <0 or >1_000_000)return Outcome.Invalid;
        if(Roster.Find(attacker) is not {} p||!p.Alive||!p.Eligible)return Outcome.Missing;
        long dx=(long)p.X-center.X,dy=(long)p.Y-center.Y;
        if(dx*dx+dy*dy>(long)range*range)return Outcome.OutOfRange;
        if(now<Roster.NextAttack(attacker))return Outcome.Cooldown;
        return attackLine(new(p.X,p.Y),center) switch
        {
            true=>Outcome.Ok,
            false=>Outcome.Blocked,
            null=>Outcome.Invalid
        };
    }

    public Outcome ReservePlayerFieldSkill(TargetIdentity attacker,PursuitPoint center,int now,
        int range,int swing,Func<PursuitPoint,PursuitPoint,bool?> attackLine)
    {
        if(swing<=0)return Outcome.Invalid;
        var result=CheckPlayerFieldSkill(attacker,center,now,range,attackLine);
        if(result!=Outcome.Ok)return result;
        Roster.SetNextAttack(attacker,(long)now+swing);
        lastEvent=now;
        return Outcome.Ok;
    }

    // Zone.c sbe_BlastLocate: select live enemies around reserved XY at impact,
    // not around the caster, then sort and cap. Stable ID tie-break is local.
    // No target snapshot is retained across ticks; a valid empty area is distinct
    // from an absent caster. Eligibility is a trusted gameplay capability filter.
    public IReadOnlyList<int>? SelectPlayerFieldTargets(TargetIdentity attacker,PursuitPoint center,
        int now,int radius,int limit,Func<int,bool> eligible,Action<int,int>? observeCounts=null)
    {
        OutsideTick();
        if(now<0||now<lastTick||now<lastEvent||radius is <=0 or >1_000_000||
            limit is <1 or >255||center.X is <0 or >1_000_000||center.Y is <0 or >1_000_000||
            Roster.Find(attacker) is not {} p||!p.Alive||!p.Eligible)return null;
        long radiusSquared=(long)radius*radius;
        long Distance(PursuitPoint point)
        {
            long dx=(long)point.X-center.X,dy=(long)point.Y-center.Y;
            return dx*dx+dy*dy;
        }
        int inRadius=0,eligibleCount=0;
        var selected=mobs.Where(k=>k.Value.Health.Alive)
            .Select(k=>(Id:k.Key,DistanceSquared:Distance(k.Value.Actor.Position)))
            .Where(k=>
            {
                if(k.DistanceSquared>radiusSquared)return false;
                inRadius++;
                if(!eligible(k.Id))return false;
                eligibleCount++;return true;
            })
            .OrderBy(k=>k.DistanceSquared).ThenBy(k=>k.Id).Take(limit).Select(k=>k.Id).ToArray();
        observeCounts?.Invoke(inRadius,eligibleCount);
        return selected;
    }

    public Outcome CheckPlayerSkill(TargetIdentity attacker, int mobId, int nowTenths,
        PlayerAttackRules rules)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths < lastTick || nowTenths < lastEvent ||
            rules.Range is < 0 or > 1_000_000 || rules.CooldownTenths <= 0 || rules.ThreatRatePermille < 0)
            return Outcome.Invalid;
        if (Roster.Find(attacker) is not TargetCandidate c || !c.Alive || !c.Eligible ||
            !mobs.TryGetValue(mobId, out var entry) || !entry.Health.Alive)
            return Outcome.Missing;
        var position = entry.Actor.Position;
        long dx = (long)c.X - position.X, dy = (long)c.Y - position.Y;
        if (dx * dx + dy * dy > (long)rules.Range * rules.Range) return Outcome.OutOfRange;
        if (nowTenths < Roster.NextAttack(attacker)) return Outcome.Cooldown;
        if (!visible(MapId,new(c.X,c.Y),position)) return Outcome.Blocked;
        return Outcome.Ok;
    }

    public PlayerAttackAttempt TryPlayerSkill(TargetIdentity attacker, int mobId, int nowTenths,
        PlayerAttackRules rules, Func<int?> resolveDamage)
    {
        var validation=CheckPlayerSkill(attacker,mobId,nowTenths,rules);
        if(validation!=Outcome.Ok) return new(validation,null);
        var entry=mobs[mobId];
        if (resolveDamage() is not int damage || damage < 0) return new(Outcome.Invalid,null);
        var hit = damage == 0 ? new PlayerHitResult(0,entry.Health,false){Missed=true,HpOrder=entry.Actor.NextHpOrder()} :
            ApplyPlayerHit(mobId,attacker,damage,rules.ThreatRatePermille,nowTenths);
        Roster.SetNextAttack(attacker,(long)nowTenths+rules.CooldownTenths);
        lastEvent = nowTenths;
        return new(Outcome.Ok,hit);
    }

    // A validated launch reserves swing time without applying HP changes.
    public Outcome ReservePlayerSkill(TargetIdentity attacker,int mobId,int nowTenths,PlayerAttackRules rules)
    {
        var validation=CheckPlayerSkill(attacker,mobId,nowTenths,rules);
        if(validation!=Outcome.Ok) return validation;
        Roster.SetNextAttack(attacker,(long)nowTenths+rules.CooldownTenths);
        lastEvent=nowTenths;
        return Outcome.Ok;
    }

    // Already launched object skill: no second range or swing gate. The host
    // verifies the same target generation, and this map checks both actors.
    public PlayerAttackAttempt ResolvePlayerSkillImpact(TargetIdentity attacker,int mobId,int nowTenths,
        int threatRate,Func<int?> resolveDamage)
    {
        OutsideTick();
        if(nowTenths<0 || nowTenths<lastTick || nowTenths<lastEvent || threatRate<0)
            return new(Outcome.Invalid,null);
        if(Roster.Find(attacker) is not TargetCandidate p || !p.Alive || !p.Eligible ||
            !mobs.TryGetValue(mobId,out var entry) || !entry.Health.Alive) return new(Outcome.Missing,null);
        if(resolveDamage() is not int damage || damage<0) return new(Outcome.Invalid,null);
        var hit=damage==0 ? new PlayerHitResult(0,entry.Health,false){Missed=true,HpOrder=entry.Actor.NextHpOrder()} :
            ApplyPlayerHit(mobId,attacker,damage,threatRate,nowTenths);
        lastEvent=nowTenths;
        return new(Outcome.Ok,hit);
    }

    // The reviewed action-27 baseline cannot kill. It can outlive its
    // caster, but only a still-present, generation-qualified caster adds hate.
    public MobPeriodicHit? ApplyNonlethalPeriodicDamage(int mobId,TargetIdentity caster,int stateIndex,int damage,int nowTenths)
        => ApplyPeriodicDamage(mobId,caster,stateIndex,damage,0,nowTenths);

    // Action 67 can remove the last HP. Reuse the authoritative reward transaction
    // for a present caster; a stale incarnation cannot receive or redirect rewards.
    public MobPeriodicHit? ApplyPeriodicDamage(int mobId,TargetIdentity caster,int stateIndex,int damage,int lethal,int nowTenths)
    {
        OutsideTick();
        if(nowTenths<0||nowTenths<lastTick||nowTenths<lastEvent||
            stateIndex is <0 or >=0x318||damage<0||lethal<0||(long)damage+lethal is <1 or >ushort.MaxValue)
            throw new ArgumentException("Invalid periodic damage");
        if(!mobs.TryGetValue(mobId,out var entry)||!entry.Health.Alive)return null;
        int applied=Math.Min(entry.Health.Hp,Math.Min(damage,entry.Health.Hp-1)+lethal);
        if(applied==0)return null;
        if(lethal>0&&Roster.Find(caster) is {Alive:true,Eligible:true})
        {
            var hit=ApplyPlayerHit(mobId,caster,applied,1000,nowTenths);
            return new(mobId,stateIndex,hit.AppliedDamage,hit.Health)
                {HpOrder=hit.HpOrder,Caster=caster,ExperienceAwarded=hit.ExperienceAwarded,DropId=hit.DropId};
        }
        var hp=entry.Health with {Hp=entry.Health.Hp-applied};
        if(Roster.Find(caster) is {Alive:true,Eligible:true})
        {
            ObserveMobThreat(mobId,caster,applied,1000,nowTenths);
            settledEmpty=false;
        }
        mobs[mobId]=(entry.Actor,entry.Strike,entry.Facing,hp,entry.Reward);
        if(!hp.Alive){entry.Actor.CancelReinforcedMovement();fineTravellers.Remove(mobId);}
        lastEvent=nowTenths;
        return new(mobId,stateIndex,applied,hp){HpOrder=entry.Actor.NextHpOrder()};
    }

    // Trusted resolver only: the hit has already been validated and calculated.
    // Not a client command: range, visibility, cooldown and hit roll belong to the resolver.
    public PlayerHitResult ApplyPlayerHit(int mobId, TargetIdentity attacker, int resolvedDamage,
        int ratePermille, int nowTenths)
    {
        OutsideTick();
        if (resolvedDamage < 0 || ratePermille < 0 || nowTenths < 0 ||
            nowTenths < lastTick || nowTenths < lastEvent ||
            Roster.Find(attacker) is not TargetCandidate c || !c.Alive || !c.Eligible)
            throw new ArgumentException("Invalid resolved hit");
        var entry = mobs[mobId];
        if (!entry.Health.Alive) throw new ArgumentException("Dead mob cannot receive hits");
        int applied = Math.Min(resolvedDamage, entry.Health.Hp);
        var health = entry.Health with { Hp = entry.Health.Hp - applied };
        // Check reward arithmetic before mutating HP or threat.
        int xp = health.Alive ? 0 : entry.Reward.Experience;
        long nextXp = checked(Roster.Progress(attacker).Experience + xp);
        MapItemReward?[] rewards = health.Alive ? [] :
            entry.Reward.RollItems is { } roller ? roller(attacker).Select(item => (MapItemReward?)item).ToArray() :
            entry.Reward.Item is { } item ? [item] : entry.Reward.DropToken ? [null] : [];
        if (rewards.Any(item => item is { IsValid: false }))
            throw new InvalidOperationException("Invalid rolled item reward");
        // Resolve all durations before mutating health, experience or drop state.
        var lifetimes = rewards.Select(item => item.HasValue && itemLifetime is not null
            ? (MapDropLifetime?)itemLifetime(item.Value.ItemId) : null).ToArray();
        _ = checked(lastDropId + rewards.Length);
        long? dropId = rewards.Length == 0 ? null : lastDropId + 1;
        ObserveMobThreat(mobId,attacker,applied,ratePermille,nowTenths);
        mobs[mobId] = (entry.Actor, entry.Strike, entry.Facing, health, entry.Reward);
        if(!health.Alive){entry.Actor.CancelReinforcedMovement();fineTravellers.Remove(mobId);}
        if (xp > 0) Roster.SetExperience(attacker, nextXp);
        for (int i = 0; i < rewards.Length; i++)
        {
            long id = ++lastDropId;
            var drop = new MapLootDrop(id, mobId, attacker, entry.Actor.Position) { Item = rewards[i] };
            if (lifetimes[i] is { } lifetime)
            {
                long release = (long)nowTenths + lifetime.ReleaseTenths;
                long erase = (long)nowTenths + lifetime.VanishTenths;
                drop = drop with { ReleaseAt = release, EraseAfter = erase };
                dropEvents.Add((release, id, false));
                // Native so_Routine erases only when current tick > EraseTime.
                dropEvents.Add((erase + 1, id, true));
            }
            drops.Add(id, drop);
        }
        settledEmpty = false;
        lastEvent = nowTenths;
        return new(applied, health, !health.Alive) { ExperienceAwarded = xp, DropId = dropId, HpOrder=entry.Actor.NextHpOrder() };
    }

    // Snapshot of actual item drops in the viewer's radius; tokens remain internal.
    public IReadOnlyList<MapLootDrop> CaptureVisibleItemDrops(TargetIdentity viewer, int radius)
    {
        OutsideTick();
        if (radius is <= 0 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(radius));
        if (Roster.Find(viewer) is not TargetCandidate p || !p.Alive || !p.Eligible)
            return Array.Empty<MapLootDrop>();
        long limit = (long)radius * radius;
        return Array.AsReadOnly(drops.Values.Where(d =>
        {
            long dx = (long)d.Position.X - p.X, dy = (long)d.Position.Y - p.Y;
            return d.Item.HasValue && Math.Abs(dx) <= radius && Math.Abs(dy) <= radius &&
                dx * dx + dy * dy <= limit;
        }).OrderBy(d => d.Id).ToArray());
    }

    public MapLootDrop? FindDrop(long id) => drops.TryGetValue(id, out var d) ? d : null;

    // Zone.c so_ItemDrop uses the dropper's authoritative location, not the
    // requested XY. Prepare all fallible data before the inventory commit.
    public Outcome TryDropPlayerItem(TargetIdentity source,MapItemReward item,int nowTenths,Func<Outcome> commit)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(commit);
        if(!item.IsValid||nowTenths<0||nowTenths<lastTick||nowTenths<lastEvent)return Outcome.Invalid;
        if(Roster.Find(source) is not TargetCandidate player||!player.Alive||!player.Eligible)return Outcome.Missing;
        // The native ground-item handle pool has 3000 entries.
        if(drops.Count>=3000)return Outcome.Full;
        var pos=new PursuitPoint(player.X,player.Y);
        if(!navigation.CanTraverse(MapId,pos,pos))return Outcome.Blocked;
        MapDropLifetime? lifetime;
        try{lifetime=itemLifetime?.Invoke(item.ItemId);}
        catch(InvalidDataException){return Outcome.Invalid;}
        long id=checked(lastDropId+1);
        var drop=new MapLootDrop(id,0,source,pos){Item=item};
        if(lifetime is {} timing)
            drop=drop with {ReleaseAt=(long)nowTenths+timing.ReleaseTenths,
                EraseAfter=(long)nowTenths+timing.VanishTenths};
        // Single map owner: no observer can pick up an item before the
        // removal from the source inventory has been saved successfully.
        var result=commit();
        if(result!=Outcome.Ok)return result;
        lastDropId=id;
        drops.Add(id,drop);
        if(drop.ReleaseAt is long release)dropEvents.Add((release,id,false));
        if(drop.EraseAfter is long erase)dropEvents.Add((erase+1,id,true));
        lastEvent=nowTenths;
        return Outcome.Ok;
    }

    // Range is supplied by the trusted host; there is no client-facing endpoint yet.
    public Outcome TryLoot(long dropId, TargetIdentity collector, int range) =>
        CollectDrop(dropId, collector, range, null);

    // Trusted serial world owner supplies a non-reentrant inventory acceptance callback.
    // Failed acceptance leaves the drop intact; item drops never increment the token counter.
    public Outcome TryLootItem(long dropId, TargetIdentity collector, int range, Func<MapItemReward, Outcome> accept)
    {
        ArgumentNullException.ThrowIfNull(accept);
        return CollectDrop(dropId, collector, range, accept);
    }

    private Outcome CollectDrop(long dropId, TargetIdentity collector, int range, Func<MapItemReward, Outcome>? accept)
    {
        OutsideTick();
        if (range is < 0 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(range));
        if (!drops.TryGetValue(dropId, out var drop) ||
            Roster.Find(collector) is not TargetCandidate c || !c.Alive || !c.Eligible)
            return Outcome.Missing;
        if (!drop.CanLoot(collector)) return Outcome.NotOwner;
        long dx = (long)c.X - drop.Position.X, dy = (long)c.Y - drop.Position.Y;
        if (dx * dx + dy * dy > (long)range * range) return Outcome.OutOfRange;
        if (!visible(MapId, new(c.X, c.Y), drop.Position)) return Outcome.Blocked;
        if (drop.Item is { } item)
        {
            if (accept is null) return Outcome.Invalid;
            var result = accept(item);
            if (result != Outcome.Ok) return result;
        }
        else
        {
            if (accept is not null) return Outcome.Invalid;
            if (!Roster.CollectToken(collector)) return Outcome.Full;
        }
        RemoveDrop(dropId);
        return Outcome.Ok;
    }

    private bool RemoveDrop(long id)
    {
        if (!drops.Remove(id, out var drop)) return false;
        if (drop.ReleaseAt is long release) dropEvents.Remove((release, id, false));
        if (drop.EraseAfter is long erase) dropEvents.Remove((erase + 1, id, true));
        return true;
    }

    private void AdvanceDrops(int nowTenths)
    {
        while (dropEvents.Count != 0 && dropEvents.Min.Due <= nowTenths)
        {
            var next = dropEvents.Min;
            dropEvents.Remove(next);
            if (next.Erase) RemoveDrop(next.Id);
            else if (drops.TryGetValue(next.Id, out var drop))
                drops[next.Id] = drop with { IsPublic = true };
        }
    }

    public bool ExpireDrop(long dropId)
    {
        OutsideTick();
        return RemoveDrop(dropId);
    }

    public MapCombatTick Tick(int nowTenths,bool fineMobMovement=false)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths <= lastTick || nowTenths < lastEvent)
            throw new ArgumentException("Invalid map tick");
        lastTick = nowTenths;
        AdvanceDrops(nowTenths);
        LastPathFrame = default;
        fineClock=fineMobMovement;
        fineTravellers.Clear();
        if (mobs.Count == 0)
            return new(MapId, nowTenths, 0, 0, Array.Empty<MapMobTick>());
        // A previous real tick must have drained all combat state. A connected player
        // (even dead/ineligible) prevents sleeping. Global map time still advances.
        if (sleepEmptyMaps && settledEmpty && Roster.Count == 0)
            return new(MapId, nowTenths, 0, 0, Array.Empty<MapMobTick>()) { Sleeping = true };
        settledEmpty = false;
        running = true;
        var bounded = navigation as IMobBudgetNavigation;
        bool frameStarted = false;
        try
        {
            if (bounded is not null) { bounded.BeginFrame(MapId); frameStarted = true; }
            var index = Roster.BuildIndex(bucketSize);
            var results = new MapMobTick[mobs.Count];
            int i = 0;
            bool canSleep = sleepEmptyMaps && Roster.Count == 0;
            foreach (var (id, entry) in mobs)
            {
                if (bounded is IMobFairBudgetNavigation fair) fair.SetActor(MapId, id);
                results[i++] = new(id, entry.Strike.Tick(Roster, index, selector, navigation,
                    visible, entry.Facing, nowTenths, entry.Health.Alive,fineMobMovement));
                if(fineMobMovement&&entry.Health.Alive&&entry.Actor.HasFineTravel)fineTravellers.Add(id);
                if (canSleep && !entry.Strike.IsQuiescent) canSleep = false;
            }
            settledEmpty = canSleep;
            return new(MapId, nowTenths, 1, index.CandidateCount, Array.AsReadOnly(results));
        }
        finally
        {
            try { if (frameStarted) LastPathFrame = bounded!.EndFrame(MapId); }
            finally { running = false; }
        }
    }
}
