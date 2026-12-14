using FiestaLab.Core;
using FiestaLab.EmuZone;

namespace FiestaLab.Content;

// Explicit host conversion policy. No silent guess about NA2016 units or strength.
public readonly record struct MobRuntimeRules(int Strength, int AttackRange, MobStepBudget Steps,
    MobStrikeTiming Timing, int InitialThreat, bool DropSyntheticToken = false, int RespawnDelayTenths = 0)
{
    public MapItemReward? ItemDrop { get; init; }
}

// Single-owner composition of the immutable SHN catalogues and the newer map combat simulation.
// Keep definitions shared; create independent runtime state for each spawn.
public readonly record struct VisibleMob(int RuntimeId, int DefinitionId, PursuitPoint Position)
{
    public int Level { get; init; }
    public MapMobHealth Health { get; init; }
    public ActiveMobSlow? Slow {get;init;}
    public long SlowRemainingTicks {get;init;}
    public ActiveMobBleed? Bleed {get;init;}
    public long BleedRemainingTicks {get;init;}
    public ActiveMobBleed? Poison {get;init;}
    public long PoisonRemainingTicks {get;init;}
    public ActiveMobArmourBreak? ArmourBreak {get;init;}
    public long ArmourBreakRemainingTicks {get;init;}
}
public sealed record MobSpawnFailure(int Id,string GroupIndex,string MobName,int Attempts);
public sealed record NavigablePopulationResult(int Spawned,IReadOnlyList<MobSpawnFailure> Failures);

public sealed class CatalogCombatMap
{
    private readonly MobCatalog mobs;
    private readonly MobWeaponCatalog weapons;
    private readonly Func<MobDefinition, MobAttackDefinition, MobRuntimeRules> runtime;
    private readonly Func<TargetIdentity, PhysicalDefenseProfile> playerDefense;
    private readonly Func<TargetIdentity,MagicalDefenseProfile>? playerMagicDefense;
    private readonly IMobNavigation navigation;
    private readonly Func<int,PursuitPoint,PursuitPoint,bool> portalVisibility;
    private readonly Func<TargetIdentity, int?>? playerStepBudget;
    private readonly int roll;
    private readonly Func<int>? magicRoll;
    private readonly Func<int>? physicalRoll;
    private readonly Func<MobDefinition,string?,TargetIdentity,IReadOnlyList<MapItemReward>>? rollDrops;
    private readonly Func<TargetIdentity,PhysicalAttackProfile> playerAttack;
    private readonly bool useDataAttackTiming;
    private readonly MobImpactPolicy impactPolicy;
    private readonly AbnormalStateCatalog? curseCatalog;
    private readonly Action<TargetIdentity,FlatTbCurseProfile,int,int>? curseImpact;
    private readonly Func<int>? curseRoll;
    private readonly Func<int>? mobSkillStatusRoll;
    private readonly MapCombatSimulation map;
    private sealed record Slot(MobDefinition Definition, MobAttackDefinition Weapon, MobActor Actor,
        PursuitPoint SpawnPoint, int Facing, MobRuntimeRules Rules, string? GroupIndex, Func<PursuitPoint>? Resample);
    private readonly Dictionary<int, Slot> instances = new();
    // Sparse active states: empty maps do not scan all actors for DOT.
    private readonly Dictionary<(int MobId,int StateIndex),MobBleedState> bleeds=new();
    // Only the two reviewed distinct native Type/SubType families can enter this dictionary.
    private readonly Dictionary<int,ActiveMobArmourBreak> armourBreaks=new();
    private int normalAttackTick;
    private ActiveMobArmourBreak? ArmourBreakAt(int id,int now) =>
        armourBreaks.TryGetValue(id,out var effect)&&now<effect.ExpiresAt?effect:null;
    private PhysicalDefenseProfile EffectiveDefense(int id,int now)
    {
        var basis=instances[id].Definition.Defense;
        return ArmourBreakAt(id,now) is {} active?active.Project(basis):basis;
    }
    private void ClearPeriodicStates(int id){bleeds.Remove((id,51));bleeds.Remove((id,55));armourBreaks.Remove(id);}
    private readonly SortedSet<(long Due, int Id)> respawns = new();
    private readonly Dictionary<int, long> dueById = new();
    public int PendingRespawns => dueById.Count;
    public int MapId => map.MapId;
    public int MobCount => map.MobCount;
    public int DropCount => map.DropCount;
    public MapCombatRoster Roster => map.Roster;

    public CatalogCombatMap(int mapId, int bucketSize, MobCatalog mobs, MobWeaponCatalog weapons,
        IMobNavigation navigation, Func<int, PursuitPoint, PursuitPoint, bool> visible,
        Func<TargetIdentity, PlayerAttackRules?> playerRules,
        Func<TargetIdentity, PhysicalAttackProfile> playerAttack,
        Func<TargetIdentity, PhysicalDefenseProfile> playerDefense,
        Func<MobDefinition, MobAttackDefinition, MobRuntimeRules> runtime, int rollPermille,
        bool sleepEmptyMaps = true, bool fastEmptyFrames = true,
        Func<TargetIdentity, int?>? playerStepBudget = null, bool useDataAttackTiming = false, MobImpactPolicy impactPolicy = MobImpactPolicy.Revalidate, Func<int>? magicRoll = null, Func<int>? physicalRoll = null,
        Func<MobDefinition,string?,TargetIdentity,IReadOnlyList<MapItemReward>>? rollDrops = null,
        Func<ushort, MapDropLifetime>? itemLifetime = null,
        Func<TargetIdentity,MagicalDefenseProfile>? playerMagicDefense=null,
        AbnormalStateCatalog? curseCatalog=null,
        Action<TargetIdentity,FlatTbCurseProfile,int,int>? curseImpact=null,Func<int>? curseRoll=null,
        Func<int>? mobSkillStatusRoll=null)
    {
        this.mobs = mobs ?? throw new ArgumentNullException(nameof(mobs));
        this.weapons = weapons ?? throw new ArgumentNullException(nameof(weapons));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        portalVisibility = visible ?? throw new ArgumentNullException(nameof(visible));
        this.playerStepBudget = playerStepBudget;
        this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        this.playerDefense = playerDefense ?? throw new ArgumentNullException(nameof(playerDefense));
        this.playerMagicDefense=playerMagicDefense;
        if((curseCatalog is null)!=(curseImpact is null) || (curseCatalog is null)!=(curseRoll is null))
            throw new ArgumentException("Curse impact requires catalogue, sink and RNG together");
        this.curseCatalog=curseCatalog;this.curseImpact=curseImpact;this.curseRoll=curseRoll;
        this.mobSkillStatusRoll=mobSkillStatusRoll;
        ArgumentNullException.ThrowIfNull(playerRules);
        this.playerAttack=playerAttack ?? throw new ArgumentNullException(nameof(playerAttack));
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        roll = rollPermille;
        this.magicRoll = magicRoll;
        this.physicalRoll = physicalRoll;
        this.rollDrops = rollDrops;
        this.useDataAttackTiming = useDataAttackTiming;
        this.impactPolicy = impactPolicy;
        var attacks = new EmuZonePlayerAttackResolver(playerRules, playerAttack,
            id => EffectiveDefense(id,normalAttackTick), roll, physicalRoll);
        map = new MapCombatSimulation(mapId, bucketSize, new EmuZoneTargeting(fastEmptyFrames), navigation, visible, attacks, sleepEmptyMaps, itemLifetime);
    }

    public void Spawn(int id, string name, PursuitPoint position, int facing = 0) =>
        SpawnCore(id, name, position, facing, null, null, null);

    private void SpawnCore(int id, string name, PursuitPoint position, int facing,
        int? delay, string? groupIndex, Func<PursuitPoint>? resample)
    {
        if (id <= 0 || instances.ContainsKey(id)) throw new ArgumentException("Invalid or duplicate mob handle");
        var mob = mobs.Get(name);
        if (!mob.Fightable || mob.Targeting.DetectCode is < 0 or > 2 ||
            mob.Targeting.DetectRange > 1_000_000 || mob.Targeting.CutDistance > 1_000_000)
            throw new ArgumentException("Unsupported combat mob");
        var weapon = weapons.NormalAgainstPlayer(mob.Name);
        if (weapon is null || (weapon.HitType!=0 &&
            (playerMagicDefense is null || (!MobMagicalStrikeProfiles.Supports(mob,weapon) &&
                (curseCatalog is null || FlatTbCurseProfile.Resolve(curseCatalog,weapon) is null)))))
            throw new ArgumentException("No supported normal attack");
        var rules = runtime(mob, weapon);
        if (useDataAttackTiming) rules = rules with { Timing = weapon.HitType==1
            ? MobTimingProfiles.CreateMagical(weapon,allowOverlappingImpacts:impactPolicy==MobImpactPolicy.QueuedCommitted)
            : MobTimingProfiles.Create(weapon, allowOverlappingImpacts: impactPolicy == MobImpactPolicy.QueuedCommitted) };
        if (delay is int value) rules = rules with { RespawnDelayTenths = value };
        if (rules.RespawnDelayTenths < 0) throw new ArgumentException("Negative respawn delay");
        var strike = CreateStrike(mob,weapon,rules);
        var actor = new MobActor(MapId, position, mob.Targeting, mob.Pursuit,
            rules.Steps, rules.AttackRange, rules.InitialThreat);
        if (!navigation.CanTraverse(MapId, position, position))
            throw new ArgumentException("Blocked spawn position");
        map.AddMob(id, actor, rules.Timing, strike, facing, mob.MaxHp,
            new MapMobReward(mob.Experience, rules.DropSyntheticToken) { Item = rules.ItemDrop,
                RollItems = rollDrops is null ? null : attacker => rollDrops(mob,groupIndex,attacker) }, impactPolicy);
        instances.Add(id, new(mob, weapon, actor, position, facing, rules, groupIndex, resample));
    }

    private IMobStrikeDamage CreateStrike(MobDefinition mob,MobAttackDefinition weapon,MobRuntimeRules rules)
    {
        if(weapon.HitType==1 && playerMagicDefense is not null)
        {
            if(weapon.StatusRate!=0)
            {
                if(curseCatalog is null || curseImpact is not {} sink || curseRoll is not {} rng)
                    throw new ArgumentException("Missing curse impact configuration");
                var attack=MobMagicalStrikeProfiles.CreateWithCurse(mob,weapon,curseCatalog,out var curse);
                return new EmuZoneMagicalStrike(attack,playerMagicDefense,roll,magicRoll,
                    (victim,now)=>sink(victim,curse,rng(),now));
            }
            return new EmuZoneMagicalStrike(MobMagicalStrikeProfiles.Create(mob,weapon),playerMagicDefense,roll,magicRoll);
        }
        var profile=MobPhysicalStrikeProfiles.Create(mob,weapon,rules.Strength) with
            {Dexterity=mob.Dexterity ?? 0,Aim=weapon.PhysicalHit};
        return new EmuZonePhysicalStrike(profile,playerDefense,roll,physicalRoll);
    }

    // The trusted host binds the source map name to this numeric map.
    // Roll back newly created slots on ordinary validation failures.
    public int Populate(MobRegenPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Slots.Any(s => instances.ContainsKey(s.Id)))
            throw new ArgumentException("Spawn handle collision");
        var added = new List<int>();
        try
        {
            foreach (var slot in plan.Slots)
            {
                SpawnCore(slot.Id, slot.MobName, slot.Position, 0, slot.DelayTenths,
                    slot.Group.GroupIndex, slot.RespawnSampler());
                added.Add(slot.Id);
            }
            return added.Count;
        }
        catch
        {
            foreach (int id in added) RemoveMob(id);
            throw;
        }
    }

    // Opt-in bounded rejection sampling for static terrain. Keep legacy strict Populate unchanged.
    // Failed initial slots are reported, not spawned elsewhere or silently counted as alive.
    public NavigablePopulationResult PopulateNavigable(MobRegenPlan plan,int maxAttempts=32)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if(maxAttempts is <1 or >256)throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        if(plan.Slots.Any(s=>instances.ContainsKey(s.Id)))
            throw new ArgumentException("Spawn handle collision");
        var added=new List<int>();
        var failures=new List<MobSpawnFailure>();
        try
        {
            foreach(var slot in plan.Slots)
            {
                var sample=slot.RespawnSampler();
                var point=slot.Position;
                bool found=false;
                for(int attempt=0;attempt<maxAttempts;attempt++)
                {
                    if(attempt!=0)point=sample();
                    if(navigation.CanTraverse(MapId,point,point)){found=true;break;}
                }
                if(!found)
                {
                    failures.Add(new(slot.Id,slot.Group.GroupIndex,slot.MobName,maxAttempts));
                    continue;
                }
                // The same sampler continues after the accepted draw on subsequent respawns.
                SpawnCore(slot.Id,slot.MobName,point,0,slot.DelayTenths,slot.Group.GroupIndex,sample);
                added.Add(slot.Id);
            }
            return new(added.Count,failures.AsReadOnly());
        }
        catch
        {
            foreach(int id in added)RemoveMob(id);
            throw;
        }
    }

    // Authorized arrival, not a client teleport command.
    public Outcome AcceptPlayer(TargetIdentity id, PursuitPoint arrival, MapPlayerState state)
    {
        if (arrival.X is < -1_000_000 or > 1_000_000 || arrival.Y is < -1_000_000 or > 1_000_000 ||
            !navigation.CanTraverse(MapId, arrival, arrival)) return Outcome.Blocked;
        return Roster.AcceptTransfer(id, arrival, state);
    }

    internal Outcome RevivePlayer(TargetIdentity old,TargetIdentity next,PursuitPoint arrival,int hp)
    {
        if(!navigation.CanTraverse(MapId,arrival,arrival)) return Outcome.Blocked;
        return Roster.Revive(old,next,arrival,hp);
    }

    // A single authoritative step. The world owner controls cadence and the clock.
    internal bool PortalVisible(PursuitPoint from, PursuitPoint to) => portalVisibility(MapId,from,to);

    internal Outcome RelocateLaboratory(TargetIdentity id, PursuitPoint target)
    {
        if (Roster.Find(id) is not TargetCandidate p || !p.Alive || !p.Eligible)
            return Outcome.Missing;
        if (target.X is < 0 or > 1_000_000 || target.Y is < 0 or > 1_000_000 ||
            !navigation.CanTraverse(MapId, target, target)) return Outcome.Blocked;
        Roster.Move(id, target.X, target.Y);
        return Outcome.Ok;
    }

    internal Outcome TryMove(TargetIdentity id, PursuitPoint target)
    {
        if (Roster.Find(id) is not TargetCandidate p || !p.Alive || !p.Eligible)
            return Outcome.Missing;
        if (target.X is < -1_000_000 or > 1_000_000 || target.Y is < -1_000_000 or > 1_000_000)
            return Outcome.Blocked;
        if (playerStepBudget?.Invoke(id) is not int budget) return Outcome.Invalid;
        if (budget is <= 0 or > 1_000_000) throw new InvalidOperationException("Invalid server movement budget");
        long dx = (long)target.X - p.X, dy = (long)target.Y - p.Y;
        if (dx == 0 && dy == 0) return Outcome.Invalid;
        if (dx * dx + dy * dy > (long)budget * budget) return Outcome.OutOfRange;
        if (!navigation.CanTraverse(MapId, new(p.X,p.Y), target)) return Outcome.Blocked;
        Roster.Move(id,target.X,target.Y);
        return Outcome.Ok;
    }

    public string? GroupIndex(int id) => instances[id].GroupIndex;
    public MobDefinition Definition(int id) => instances[id].Definition;
    public MobAttackDefinition Weapon(int id) => instances[id].Weapon;
    public PursuitPoint Position(int id) => instances[id].Actor.Position;
    public MapMobHealth Health(int id) => map.Health(id);
    internal ushort? ReserveTargetHpOrder(int id)=>map.ReserveTargetHpOrder(id);

    // Read-only projection for a trusted Zone host. No new spawns or AI updates.
    internal IReadOnlyList<VisibleMob> CaptureVisibleMobs(TargetIdentity viewer, int radius,int nowTenths)
    {
        if (radius is <= 0 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(radius));
        var player = Roster.Find(viewer);
        if (player is not TargetCandidate p || !p.Alive || !p.Eligible)
            return Array.Empty<VisibleMob>();
        long limit = (long)radius * radius;
        var result = new List<VisibleMob>();
        foreach (var (id, slot) in instances.OrderBy(pair => pair.Key))
        {
            var health = map.Health(id);
            if (!health.Alive) continue;
            var position = slot.Actor.Position;
            long dx = (long)position.X - p.X, dy = (long)position.Y - p.Y;
            if (Math.Abs(dx) >= radius || Math.Abs(dy) >= radius || dx * dx + dy * dy >= limit) continue;
            var slow=slot.Actor.SlowAt(nowTenths);
            var bleed=bleeds.GetValueOrDefault((id,55))?.At(nowTenths);
            var poison=bleeds.GetValueOrDefault((id,51))?.At(nowTenths);
            var armourBreak=ArmourBreakAt(id,nowTenths);
            result.Add(new VisibleMob(id, slot.Definition.Id, position)
                { Level = slot.Definition.Level, Health = health, Slow=slow,
                  SlowRemainingTicks=slow is {} state ? state.ExpiresAt-nowTenths : 0,
                  Bleed=bleed,BleedRemainingTicks=bleed is {} dot ? dot.ExpiresAt-nowTenths : 0,
                  Poison=poison,PoisonRemainingTicks=poison is {} tox ? tox.ExpiresAt-nowTenths : 0,
                  ArmourBreak=armourBreak,ArmourBreakRemainingTicks=armourBreak is {} broken?broken.ExpiresAt-nowTenths:0 });
        }
        return result.AsReadOnly();
    }

    // Advance combat first (including sleep clock), then process only due spawn timers.
    // Newly spawned actors become eligible for their first AI tick on the next cycle.
    public MapCombatTick Tick(int nowTenths)
    {
        var result = map.Tick(nowTenths);
        foreach(var id in armourBreaks.Where(p=>nowTenths>=p.Value.ExpiresAt||!map.Health(p.Key).Alive).Select(p=>p.Key).ToArray())
            armourBreaks.Remove(id);
        // Execute after the validated map clock advances, including sleeping
        // maps. Only active effects are enumerated, one pulse per frame.
        List<MobPeriodicHit>? pulses=null;
        foreach(var (key,bleed) in bleeds.OrderBy(p=>p.Key).ToArray())
        {
            if(!map.Health(key.MobId).Alive){bleeds.Remove(key);continue;}
            int damage=bleed.Advance(nowTenths);
            if(bleed.Active is not {} active){bleeds.Remove(key);continue;}
            if(damage>0&&map.ApplyNonlethalPeriodicDamage(key.MobId,bleed.Caster,active.StateIndex,damage,nowTenths) is {} hit)
                (pulses??=new()).Add(hit);
        }
        if(pulses is not null)result=result with {PeriodicHits=pulses.AsReadOnly()};
        if (navigation is IMobBudgetNavigation && result.IndexBuilds != 0)
            result = result with { PathFrame = map.LastPathFrame };
        if (respawns.Count == 0 || respawns.Min.Due > nowTenths) return result;
        var spawned = new List<int>();
        while (respawns.Count != 0 && respawns.Min.Due <= nowTenths)
        {
            var key = respawns.Min;
            var slot = instances[key.Id];
            var spawnPoint = slot.Resample?.Invoke() ?? slot.SpawnPoint;
            if (!navigation.CanTraverse(MapId, spawnPoint, spawnPoint))
            {
                // Retry at next clock tick; do not spin if a spawn stays obstructed.
                respawns.Remove(key);
                long retry = (long)nowTenths + 1;
                respawns.Add((retry, key.Id));
                dueById[key.Id] = retry;
                continue;
            }
            var rules = slot.Rules;
            var actor = new MobActor(MapId, spawnPoint, slot.Definition.Targeting,
                slot.Definition.Pursuit, rules.Steps, rules.AttackRange, rules.InitialThreat);
            var damage=CreateStrike(slot.Definition,slot.Weapon,rules);
            map.ReplaceDeadMob(key.Id, actor, rules.Timing, damage, slot.Facing, impactPolicy);
            instances[key.Id] = slot with { Actor = actor };
            respawns.Remove(key);
            dueById.Remove(key.Id);
            spawned.Add(key.Id);
        }
        return spawned.Count == 0 ? result : result with { RespawnedMobIds = spawned.AsReadOnly() };
    }

    public PlayerAttackAttempt Attack(TargetIdentity attacker, int id, int nowTenths)
    {
        normalAttackTick=nowTenths;
        return RegisterKill(id,nowTenths,map.TryPlayerAttack(attacker,id,nowTenths));
    }

    internal object? SkillTargetToken(int id) => instances.TryGetValue(id,out var slot) ? slot.Actor : null;

    internal Outcome CheckMagic(TargetIdentity attacker,int id,int nowTenths,InstantMagicSkill skill)
    {
        if(!instances.TryGetValue(id,out var slot))return Outcome.Missing;
        if((skill.Slow is not null||skill.Bleed is not null||skill.ArmourBreak is not null) &&
            (slot.Definition.Resistance is null||mobSkillStatusRoll is null)) return Outcome.Invalid;
        if(NativeObjectSkillRange.Resolve(skill.Range,slot.Definition.AbsoluteSize) is not int range)
            return Outcome.Invalid;
        return map.CheckPlayerSkill(attacker,id,nowTenths,new PlayerAttackRules(range,
            (int)Math.Max(1L,(skill.SwingTimeMs+99L)/100),skill.AggroRate));
    }

    internal Outcome ReserveMagic(TargetIdentity attacker,int id,int nowTenths,InstantMagicSkill skill)
    {
        if(!instances.TryGetValue(id,out var slot))return Outcome.Missing;
        if(NativeObjectSkillRange.Resolve(skill.Range,slot.Definition.AbsoluteSize) is not int range)
            return Outcome.Invalid;
        return map.ReservePlayerSkill(attacker,id,nowTenths,new PlayerAttackRules(range,
            Math.Max(1,skill.SwingTimeMs/100),skill.AggroRate));
    }

    internal PlayerAttackAttempt CastMagic(TargetIdentity attacker,int id,int nowTenths,InstantMagicSkill skill,
        CharacterClassStats stats,MagicWeaponPower weapon)
    {
        int? Resolve()
        {
            if (!instances.TryGetValue(id,out var slot)) return null;
            // Read the authoritative free-stat effects at impact, just as
            // the existing equipment accuracy callback does. Do not mix
            // spent points with the captured natural class/weapon coefficients.
            var profile=playerAttack(attacker);
            if(skill.IsPhysical)
                return EmuZoneDamage.ResolvePhysicalSkill(new PhysicalAttackProfile(stats.Level,stats.Strength,weapon.Minimum,weapon.Maximum)
                    {Dexterity=stats.Dexterity,Aim=profile.Aim,FreeDamage=profile.FreeDamage,FreeAim=profile.FreeAim,AimRateDelta=profile.AimRateDelta},EffectiveDefense(id,nowTenths),
                    skill.Minimum,skill.Maximum,skill.MinimumRate,skill.MaximumRate,skill.HitRate,
                    physicalRoll?.Invoke() ?? roll,physicalRoll?.Invoke() ?? roll);
            if(slot.Definition.MentalPower is not int men || slot.Definition.MagicResistance is not int mr) return null;
            return EmuZoneDamage.ResolveMagicSkill(stats.Level,stats.Intelligence,weapon.Minimum,weapon.Maximum,
                slot.Definition.Level,men,mr,skill.Minimum,skill.Maximum,skill.MinimumRate,skill.MaximumRate,
                skill.HitRate,magicRoll?.Invoke() ?? roll,magicRoll?.Invoke(),
                stats.Dexterity,profile.Aim,slot.Definition.Dexterity ?? 0,slot.Definition.Evasion ?? 0,
                freeMagicDamage:profile.FreeMagicDamage,freeAim:profile.FreeAim,aimRateDelta:profile.AimRateDelta);
        }
        if((skill.Slow is not null||skill.Bleed is not null||skill.ArmourBreak is not null) &&
            (!instances.TryGetValue(id,out var slowTarget)||slowTarget.Definition.Resistance is null||mobSkillStatusRoll is null))
            return new(Outcome.Invalid,null);
        var result=RegisterKill(id,nowTenths,map.ResolvePlayerSkillImpact(attacker,id,nowTenths,skill.AggroRate,Resolve));
        // smo_SkillBlast: the ordinary state proc is separate from the
        // damage/miss result. Do not retain a state on a killed incarnation.
        if(skill.Slow is {} effect && result.Hit is {Killed:false} hit &&
            mobSkillStatusRoll is {} draw && effect.ShouldProc(draw()))
        {
            var target=instances[id];
            var resistance=target.Definition.Resistance!.Value.ForSubDispelIndex(effect.SubDispelIndex);
            var outcome=NativeAbnormalResistance.Resists(resistance,draw()) ? SkillStatusOutcome.Resisted :
                target.Actor.TryApplySlow(effect.StateIndex,effect.Strength,effect.ReductionPermille,effect.DurationTenths,nowTenths)
                    ? SkillStatusOutcome.Applied : SkillStatusOutcome.None;
            result=result with {Hit=hit with {SkillStatus=outcome}};
        }
        if(skill.Bleed is {} dot&&result.Hit is {Killed:false} dotHit&&
            mobSkillStatusRoll is {} dotDraw&&dot.ShouldProc(dotDraw()))
        {
            int resist=instances[id].Definition.Resistance!.Value.ForSubDispelIndex(dot.SubDispelIndex);
            var outcome=SkillStatusOutcome.Resisted;
            if(!NativeAbnormalResistance.Resists(resist,dotDraw()))
            {
                var key=(id,dot.StateIndex);
                if(!bleeds.TryGetValue(key,out var state))bleeds.Add(key,state=new MobBleedState());
                outcome=state.TryApply(dot,attacker,nowTenths)?SkillStatusOutcome.Applied:SkillStatusOutcome.None;
            }
            result=result with {Hit=dotHit with {SkillStatus=outcome}};
        }
        if(skill.ArmourBreak is {} armour&&result.Hit is {Killed:false} armourHit&&
            mobSkillStatusRoll is {} armourDraw&&armour.ShouldProc(armourDraw()))
        {
            int resist=instances[id].Definition.Resistance!.Value.ForSubDispelIndex(armour.SubDispelIndex);
            var outcome=SkillStatusOutcome.Resisted;
            if(!NativeAbnormalResistance.Resists(resist,armourDraw()))
            {
                var next=ActiveMobArmourBreak.Apply(ArmourBreakAt(id,nowTenths),armour,nowTenths);
                outcome=next.HasValue?SkillStatusOutcome.Applied:SkillStatusOutcome.None;
                if(next is {} active)armourBreaks[id]=active;
            }
            result=result with {Hit=armourHit with {SkillStatus=outcome}};
        }
        return result;
    }

    private PlayerAttackAttempt RegisterKill(int id,int nowTenths,PlayerAttackAttempt result)
    {
        if(result.Hit?.Killed==true)ClearPeriodicStates(id);
        if (result.Hit?.Killed == true && instances[id].Rules.RespawnDelayTenths > 0)
        {
            long due = (long)nowTenths + instances[id].Rules.RespawnDelayTenths;
            dueById.Add(id, due);
            respawns.Add((due, id));
        }
        return result;
    }
    internal IReadOnlyList<MapLootDrop> CaptureVisibleItemDrops(TargetIdentity viewer, int radius)
        => map.CaptureVisibleItemDrops(viewer, radius);
    public MapLootDrop? FindDrop(long id) => map.FindDrop(id);
    internal Outcome TryDropPlayerItem(TargetIdentity source,MapItemReward item,int now,Func<Outcome> commit)
        =>map.TryDropPlayerItem(source,item,now,commit);
    public Outcome TryLoot(long id, TargetIdentity collector, int range) => map.TryLoot(id, collector, range);
    internal Outcome TryLootItem(long id, TargetIdentity collector, int range, Func<MapItemReward, Outcome> accept)
        => map.TryLootItem(id, collector, range, accept);
    public bool ExpireDrop(long id) => map.ExpireDrop(id);
    public bool RemoveMob(int id)
    {
        if (!map.RemoveMob(id)) return false;
        if (!instances.Remove(id)) throw new InvalidOperationException("Catalogue map invariant broken");
        ClearPeriodicStates(id);
        if (dueById.Remove(id, out long due)) respawns.Remove((due, id));
        return true;
    }
}
