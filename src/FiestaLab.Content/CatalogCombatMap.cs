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
    public IReadOnlyList<ActiveAbnormalState> States {get;init;}=Array.Empty<ActiveAbnormalState>();
    public int StateClock {get;init;}
    public ReinforcedMovement? ForcedMotion {get;init;}
    public bool UsesNativeTravel {get;init;}
    public MobTravel? Travel {get;init;}
    public ActiveAbnormalState? State(int index)=>States.Where(x=>x.StateIndex==index).Select(x=>(ActiveAbnormalState?)x).FirstOrDefault();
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
    internal CharacterMovementSpeed? BaseMovementSpeed { get; }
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
    private readonly Action<TargetIdentity,AbnormalEffectProfile,int,int>? playerStateImpact;
    private readonly Action<TargetIdentity,AbnormalEffectProfile,int,int,PursuitPoint>? playerForcedStateImpact;
    private readonly Func<int>? mobSkillStatusRoll;
    private readonly Func<int,int>? mobTacticDraw;
    private readonly Func<int,int>? mobWanderDraw;
    private readonly MapCombatSimulation map;
    private sealed record Slot(MobDefinition Definition, MobAttackDefinition Weapon, MobActor Actor,
        PursuitPoint SpawnPoint, int Facing, MobRuntimeRules Rules, string? GroupIndex, Func<PursuitPoint>? Resample,NativeMobRoute? Route);
    private readonly Dictionary<int, Slot> instances = new();
    private sealed record BreederClock(MobRegenTiming Profile,int CurrentSeconds,int BornAt,int? DiedAt=null);
    private readonly Dictionary<int,BreederClock> breederClocks=new();
    private int populationClock;
    // A lazy map is instantiated at the world's current tick, not at epoch 0.
    // Called before it accepts a player or participates in simulation.
    internal void InitializePopulationClock(int nowTenths)
    {
        populationClock=nowTenths;
        foreach(int id in breederClocks.Keys.ToArray())
            breederClocks[id]=breederClocks[id] with {BornAt=nowTenths};
    }
    private long AdaptiveDue(int leader,int nowTenths)
    {
        var clock=breederClocks[leader];
        int death=clock.DiedAt??nowTenths;
        int seconds=clock.Profile.NextSeconds(clock.CurrentSeconds,(long)death-clock.BornAt);
        breederClocks[leader]=clock with {CurrentSeconds=seconds};
        // Native leftregen < current tick, not <=.
        return (long)nowTenths+seconds*10L+1;
    }
    private readonly Dictionary<int,int[]> familyByMob=new();
    private void RegisterFamilies(IEnumerable<MobRegenSlot> slots)
    {
        foreach(var group in slots.Where(s=>s.FamilyLeaderId.HasValue).GroupBy(s=>s.FamilyLeaderId!.Value))
        {
            var ids=group.Select(s=>s.Id).Order().ToArray();
            if(ids[0]!=group.Key)throw new InvalidOperationException("Missing family leader");
            map.LinkFamily(ids);
            foreach(int id in ids)familyByMob.Add(id,ids);
        }
    }
    public IReadOnlyList<AggroEntry> MobHate(int id)=>map.MobHate(id);
    private readonly Dictionary<int,AbnormalStateEngine> activeStates=new();
    private readonly Dictionary<int,(int Move,int Attack,bool CannotAttack)> appliedRates=new();
    private int normalAttackTick;
    private int StateArgument(int id,int action,int now)=>activeStates.TryGetValue(id,out var states)?states.Sum(action,now):0;
    private PhysicalDefenseProfile EffectiveDefense(int id,int now)
    {
        var basis=instances[id].Definition.Defense;
        return basis with {Armour=(int)Math.Max(0L,(long)basis.Armour-StateArgument(id,73,now))};
    }
    private void ClearPeriodicStates(int id)
    {
        activeStates.Remove(id);
        appliedRates.Remove(id);
    }
    private void UpdateRates(int id,int now)
    {
        var slot=instances[id];
        var state=activeStates.GetValueOrDefault(id);
        if(state?.EntangleRestrictedAt(now)==true)slot.Actor.CancelReinforcedMovement();
        int movement=state is null?1000:state.MovementRestrictedAt(now)?0:state.MovementRateAt(now);
        int rate=(int)Math.Min(10000L,1000L+StateArgument(id,21,now));
        bool cannotAttack=state?.AttackRestrictedAt(now)==true;
        if(appliedRates.GetValueOrDefault(id,(1000,1000,false))==(movement,rate,cannotAttack))return;
        slot.Actor.SetAbnormalMoveRate(movement);
        map.SetMobAttackRestricted(id,cannotAttack);
        var timing=slot.Rules.Timing;
        if(useDataAttackTiming)
            timing=slot.Weapon.HitType==1
                ?MobTimingProfiles.CreateMagical(slot.Weapon,rate,impactPolicy==MobImpactPolicy.QueuedCommitted)
                :MobTimingProfiles.Create(slot.Weapon,rate,impactPolicy==MobImpactPolicy.QueuedCommitted);
        else if(rate!=1000)
            timing=new MobStrikeTiming((int)((long)timing.WindupTenths*rate/1000),
                (int)((long)timing.PeriodTenths*rate/1000));
        map.SetMobStrikeTiming(id,timing);
        if(mobTacticDraw is not null&&slot.Actor.UsesNativeTravel&&useDataAttackTiming)
            slot.Actor.SetNativeSwingTime(NativeSwing(slot.Weapon,rate));
        if(movement==1000&&rate==1000&&!cannotAttack)appliedRates.Remove(id);
        else appliedRates[id]=(movement,rate,cannotAttack);
    }
    private readonly SortedSet<(long Due, int Id)> respawns = new();
    private readonly Dictionary<int, long> dueById = new();
    public int PendingRespawns => dueById.Count;
    public int MapId => map.MapId;
    public int MobCount => map.MobCount;
    public int DropCount => map.DropCount;
    public MapCombatRoster Roster => map.Roster;
    internal bool SetDoor(string name,bool open)=>navigation is IMapDoorNavigation doors&&doors.SetDoor(MapId,name,open);
    internal bool? DoorOpen(string name)=>navigation is IMapDoorNavigation doors?doors.DoorOpen(MapId,name):null;
    internal IReadOnlyList<string> DoorNames=>navigation is IMapDoorNavigation doors?doors.DoorNames:Array.Empty<string>();
    internal void CloseAllDoors(){if(navigation is IMapDoorNavigation doors)doors.CloseAllDoors(MapId);}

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
        Action<TargetIdentity,AbnormalEffectProfile,int,int>? playerStateImpact=null,
        Func<int>? mobSkillStatusRoll=null,bool allowSupportSkills=true,bool allowFriendlyPeers=false,bool allowFieldSkills=true,
        Func<PursuitPoint,PursuitPoint,bool?>? fieldAttackLine=null,
        CharacterMovementSpeed? playerMovementSpeed=null,
        Action<TargetIdentity,AbnormalEffectProfile,int,int,PursuitPoint>? playerForcedStateImpact=null,
        Func<int,int>? mobTacticDraw=null,Func<int,int>? mobWanderDraw=null)
    {
        AllowSupportSkills=allowSupportSkills;AllowFriendlyPeers=allowFriendlyPeers;
        this.allowFieldSkills=allowFieldSkills;this.fieldAttackLine=fieldAttackLine;
        this.mobs = mobs ?? throw new ArgumentNullException(nameof(mobs));
        this.weapons = weapons ?? throw new ArgumentNullException(nameof(weapons));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        portalVisibility = visible ?? throw new ArgumentNullException(nameof(visible));
        this.playerStepBudget = playerStepBudget;
        BaseMovementSpeed=playerMovementSpeed;
        this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        this.playerDefense = playerDefense ?? throw new ArgumentNullException(nameof(playerDefense));
        this.playerMagicDefense=playerMagicDefense;
        if((curseCatalog is null)!=(curseImpact is null) || (curseCatalog is null)!=(curseRoll is null))
            throw new ArgumentException("Curse impact requires catalogue, sink and RNG together");
        this.curseCatalog=curseCatalog;this.curseImpact=curseImpact;this.curseRoll=curseRoll;this.playerStateImpact=playerStateImpact;
        this.playerForcedStateImpact=playerForcedStateImpact;
        this.mobSkillStatusRoll=mobSkillStatusRoll;this.mobTacticDraw=mobTacticDraw;this.mobWanderDraw=mobWanderDraw;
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
        int? delay, string? groupIndex, Func<PursuitPoint>? resample,NativeMobRoute? route=null,MobRegenTiming? regenTiming=null)
    {
        if (id <= 0 || instances.ContainsKey(id)) throw new ArgumentException("Invalid or duplicate mob handle");
        var mob = mobs.Get(name);
        if (!mob.Fightable || mob.Targeting.DetectCode is < 0 or > 2 ||
            mob.Targeting.DetectRange > 1_000_000 || mob.Targeting.CutDistance > 1_000_000)
            throw new ArgumentException("Unsupported combat mob");
        var weapon = weapons.NormalAgainstPlayer(mob.Name);
        if (weapon is null || (weapon.HitType!=0 &&
            (playerMagicDefense is null || (!MobMagicalStrikeProfiles.Supports(mob,weapon) &&
                (curseCatalog is null || (playerStateImpact is null?FlatTbCurseProfile.Resolve(curseCatalog,weapon) is null:MobMagicalStrikeProfiles.ResolvePlayerEffect(curseCatalog,weapon) is null))))))
            throw new ArgumentException("No supported normal attack");
        var rules = runtime(mob, weapon);
        if (useDataAttackTiming) rules = rules with { Timing = weapon.HitType==1
            ? MobTimingProfiles.CreateMagical(weapon,allowOverlappingImpacts:impactPolicy==MobImpactPolicy.QueuedCommitted)
            : MobTimingProfiles.Create(weapon, allowOverlappingImpacts: impactPolicy == MobImpactPolicy.QueuedCommitted) };
        if (delay is int value) rules = rules with { RespawnDelayTenths = value };
        if (rules.RespawnDelayTenths < 0) throw new ArgumentException("Negative respawn delay");
        var strike = CreateStrike(id,mob,weapon,rules);
        var actor = new MobActor(MapId, position, mob.Targeting, mob.Pursuit,
            rules.Steps, rules.AttackRange, rules.InitialThreat);
        ConfigureReposition(actor,weapon);
        ConfigureWander(actor,mob,route);
        if (!navigation.CanTraverse(MapId, position, position))
            throw new ArgumentException("Blocked spawn position");
        map.AddMob(id, actor, rules.Timing, strike, facing, mob.MaxHp,
            new MapMobReward(mob.Experience, rules.DropSyntheticToken) { Item = rules.ItemDrop,
                RollItems = rollDrops is null ? null : attacker => rollDrops(mob,groupIndex,attacker) }, impactPolicy);
        instances.Add(id, new(mob, weapon, actor, position, facing, rules, groupIndex, resample,route));
        if(regenTiming is {} profile)breederClocks.Add(id,new(profile,profile.Standard,populationClock));
    }

    private static int NativeSwing(MobAttackDefinition weapon,int rate)=>
        (weapon.HitType==1?MobTimingProfiles.ComputeNormalMagical(weapon,rate):MobTimingProfiles.ComputeNormalPhysical(weapon,rate)).SwingTenths;
    private void ConfigureReposition(MobActor actor,MobAttackDefinition weapon)
    {
        if(mobTacticDraw is {} draw&&actor.UsesNativeTravel&&useDataAttackTiming)
            actor.ConfigureNativeReposition(draw,(from,to)=>FieldAttackLine(from,to)==true,NativeSwing(weapon,1000));
    }
    private void ConfigureWander(MobActor actor,MobDefinition mob,NativeMobRoute? route)
    {
        if(!actor.UsesNativeTravel||mob.DetectCode is not (0 or 1)||
            mob.WalkSpeed is not >0||mob.RoamingRestTime is not int rest||rest>ushort.MaxValue)return;
        if(mob.IsRoaming==0&&route is not null)
        {
            actor.ConfigureNativePatrol(route,(from,to)=>FieldAttackLine(from,to)==true,rest);
            return;
        }
        if(mobWanderDraw is not {} draw)return;
        if(mob.IsRoaming==0)actor.ConfigureNativeWander(draw,(from,to)=>FieldAttackLine(from,to)==true,rest);
        else if(mob.IsRoaming==1&&mob.RoamingNumber is int count&&count is >=0 and <=127&&
            mob.RoamingDistance is int distance&&distance<=ushort.MaxValue)
            actor.ConfigureNativeRoaming(draw,(from,to)=>FieldAttackLine(from,to)==true,count,distance,rest);
    }
    private IMobStrikeDamage CreateStrike(int runtimeId,MobDefinition mob,MobAttackDefinition weapon,MobRuntimeRules rules)
    {
        if(weapon.HitType==1 && playerMagicDefense is not null)
        {
            if(weapon.StatusRate!=0)
            {
                if(curseCatalog is null || curseImpact is not {} sink || curseRoll is not {} rng)
                    throw new ArgumentException("Missing curse impact configuration");
                if(playerStateImpact is {} genericSink&&MobMagicalStrikeProfiles.ResolvePlayerEffect(curseCatalog,weapon) is {} effect)
                {
                    if(effect.ForcedAction.HasValue)
                    {
                        if(playerForcedStateImpact is not {} forceSink)throw new ArgumentException("Missing forced player state impact sink");
                        return new EmuZoneMagicalStrike(MobMagicalStrikeProfiles.Create(mob,weapon with {StatusRate=0}),
                            playerMagicDefense,roll,magicRoll,(victim,now)=>forceSink(victim,effect,rng(),now,instances[runtimeId].Actor.Position));
                    }
                    return new EmuZoneMagicalStrike(MobMagicalStrikeProfiles.Create(mob,weapon with {StatusRate=0}),playerMagicDefense,roll,magicRoll,(victim,now)=>genericSink(victim,effect,rng(),now));
                }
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
                    slot.Group.GroupIndex, slot.RespawnSampler(),slot.Route,slot.Timing);
                added.Add(slot.Id);
            }
            RegisterFamilies(plan.Slots);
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
            // A family samples one location, exactly as the native breeder leader.
            // Independent groups keep their existing per-slot sampling.
            foreach(var batch in plan.Slots.GroupBy(s=>s.FamilyLeaderId??s.Id))
            {
                var leader=batch.First();
                var sample=leader.RespawnSampler();
                var point=leader.Position;
                bool found=false;
                int attempts=leader.Route is null?maxAttempts:1;
                for(int attempt=0;attempt<attempts;attempt++)
                {
                    if(attempt!=0)point=sample();
                    if(navigation.CanTraverse(MapId,point,point)){found=true;break;}
                }
                if(!found)
                {
                    foreach(var slot in batch)failures.Add(new(slot.Id,slot.Group.GroupIndex,slot.MobName,attempts));
                    continue;
                }
                foreach(var slot in batch)
                {
                    SpawnCore(slot.Id,slot.MobName,point,0,slot.DelayTenths,slot.Group.GroupIndex,
                        slot.Id==leader.Id?sample:null,slot.Route,slot.Timing);
                    added.Add(slot.Id);
                }
            }
            var accepted=added.ToHashSet();
            RegisterFamilies(plan.Slots.Where(s=>accepted.Contains(s.Id)));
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

    // Native sp_NC_ACT_STOP_REQ validates the reported endpoint's cell
    // separately from the server's own current position. This never relocates
    // the player to that reported point.
    internal bool CanStopPlayerAt(TargetIdentity id,PursuitPoint reported)=> 
        Roster.Find(id) is {Alive:true,Eligible:true}&&reported.X is >=0 and <=1_000_000&&reported.Y is >=0 and <=1_000_000&&
        navigation.CanTraverse(MapId,reported,reported);

    internal bool CanBeginPlayerPath(TargetIdentity id,PursuitPoint goal)=>
        Roster.Find(id) is {Alive:true,Eligible:true} p&&goal.X is >=0 and <=1_000_000&&goal.Y is >=0 and <=1_000_000&&
        navigation.CanTraverse(MapId,new(p.X,p.Y),goal);

    internal Outcome TryMove(TargetIdentity id, PursuitPoint target,CharacterMovementSpeed? speed=null,
        int elapsedMilliseconds=100,bool? running=null)
    {
        if (Roster.Find(id) is not TargetCandidate p || !p.Alive || !p.Eligible)
            return Outcome.Missing;
        if (target.X is < -1_000_000 or > 1_000_000 || target.Y is < -1_000_000 or > 1_000_000)
            return Outcome.Blocked;
        int? permitted=speed is {} profile
            ?running is bool run?profile.QuantizedStepBoundFor(run,elapsedMilliseconds):profile.QuantizedStepBound
            :playerStepBudget?.Invoke(id);
        if(permitted is not int budget)return Outcome.Invalid;
        if(speed.HasValue&&budget==0)return Outcome.Blocked;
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
            var states=activeStates.TryGetValue(id,out var registry)?registry.At(nowTenths):Array.Empty<ActiveAbnormalState>();
            result.Add(new VisibleMob(id,slot.Definition.Id,position)
                {Level=slot.Definition.Level,Health=health,States=states,StateClock=nowTenths,
                    ForcedMotion=slot.Actor.ReinforcedAt((long)nowTenths*100),
                    UsesNativeTravel=slot.Actor.UsesNativeTravel,Travel=slot.Actor.Travel});
        }
        return result.AsReadOnly();
    }

    // Advance combat first (including sleep clock), then process only due spawn timers.
    // Newly spawned actors become eligible for their first AI tick on the next cycle.
    private long fineMovementMilliseconds=-1;
    private long legacyPlayerMovementMilliseconds=-1;
    private long forcedPlayerSequence;
    private sealed record PlayerTravel(PlayerReinforcedMotion Motion,PursuitPoint Last,int Elapsed);
    private readonly Dictionary<TargetIdentity,PlayerTravel> forcedPlayers=new();
    private readonly Dictionary<TargetIdentity,long> forcedPlayerRevisions=new();

    internal PlayerReinforcedMotion? PlayerForcedMotion(TargetIdentity id)=>
        forcedPlayers.TryGetValue(id,out var travel)&&Roster.Find(id) is {Alive:true,Eligible:true}?travel.Motion:null;
    internal long PlayerForceRevision(TargetIdentity id)=>forcedPlayerRevisions.GetValueOrDefault(id);
    internal void CancelPlayerForcedMotion(TargetIdentity id)=>forcedPlayers.Remove(id);
    internal void ForgetPlayerForcedMotion(TargetIdentity id)
    {forcedPlayers.Remove(id);forcedPlayerRevisions.Remove(id);}
    internal void MarkPlayerForcedImpact(TargetIdentity id)
    {forcedPlayers.Remove(id);forcedPlayerRevisions[id]=checked(++forcedPlayerSequence);}
    internal bool BeginPlayerForcedMotion(TargetIdentity id,PursuitPoint source,int distance,uint keepTimeMs,bool toward,int nowTenths)
    {
        if(Roster.Find(id) is not {Alive:true,Eligible:true} p)return false;
        var origin=new PursuitPoint(p.X,p.Y);
        long now=Math.Max(fineMovementMilliseconds,(long)nowTenths*100);
        if(ReinforcedMovement.Plan(MapId,origin,source,distance,keepTimeMs,toward,
            NativeFieldSkillRange.PlayerBodySize,navigation,now) is not {} plan)return false;
        forcedPlayers[id]=new(new(plan,forcedPlayerRevisions[id]),origin,0);
        return true;
    }
    // Cumulative integer projection, capped admitted time and revalidated
    // segments. Only the authoritative map owner updates the victim roster.
    private bool AdvanceForcedPlayers(int elapsedMilliseconds,long nowMilliseconds)
    {
        bool ended=false;
        foreach(var (id,travel) in forcedPlayers.ToArray())
        {
            var plan=travel.Motion.Plan;
            if(Roster.Find(id) is not {Alive:true,Eligible:true} p||new PursuitPoint(p.X,p.Y)!=travel.Last)
            {forcedPlayers.Remove(id);ended=true;continue;}
            int admitted=(int)Math.Min(elapsedMilliseconds,Math.Max(0,nowMilliseconds-plan.StartedAtMilliseconds));
            int nextElapsed=(int)Math.Min(plan.DurationMilliseconds,(long)travel.Elapsed+admitted);
            var next=plan.PositionAt(plan.StartedAtMilliseconds+nextElapsed);
            if(next!=travel.Last)
            {
                if(!navigation.CanTraverse(MapId,travel.Last,next))
                {forcedPlayers.Remove(id);ended=true;continue;}
                Roster.Move(id,next.X,next.Y);
            }
            if(nextElapsed>=plan.DurationMilliseconds)
            {forcedPlayers.Remove(id);ended=true;}
            else forcedPlayers[id]=travel with {Last=next,Elapsed=nextElapsed};
        }
        return ended;
    }
    private void RemoveDeadForcedPlayers()
    {
        foreach(var id in forcedPlayers.Keys.ToArray())
            if(Roster.Find(id) is not {Alive:true,Eligible:true})forcedPlayers.Remove(id);
    }
    internal bool AdvanceMobMovement(int elapsedMilliseconds,long nowMilliseconds)
    {
        fineMovementMilliseconds=nowMilliseconds;
        // Both must advance; do not short-circuit the second clock.
        return map.AdvanceMobMovement(elapsedMilliseconds)|AdvanceForcedPlayers(elapsedMilliseconds,nowMilliseconds);
    }
    public MapCombatTick Tick(int nowTenths,bool fineMobMovement=false)
    {
        if(!fineMobMovement)
        {
            long now=(long)nowTenths*100;
            int elapsed=legacyPlayerMovementMilliseconds<0?0:(int)Math.Clamp(now-legacyPlayerMovementMilliseconds,0,250);
            legacyPlayerMovementMilliseconds=now;
            AdvanceForcedPlayers(elapsed,now);
        }
        // Expired modifiers no longer affect launches in this frame.
        foreach(int id in activeStates.Keys.Order().ToArray())
            if(map.Health(id).Alive)UpdateRates(id,nowTenths);
        var result = map.Tick(nowTenths,fineMobMovement);
        populationClock=nowTenths;
        RemoveDeadForcedPlayers();
        List<MobPeriodicHit>? pulses=null;
        foreach(var (id,registry) in activeStates.OrderBy(p=>p.Key).ToArray())
        {
            if(!map.Health(id).Alive){ClearPeriodicStates(id);continue;}
            foreach(var pulse in registry.Advance(nowTenths))
                if(map.ApplyPeriodicDamage(id,pulse.Caster,pulse.StateIndex,pulse.Damage,pulse.LethalDamage,nowTenths) is {} hit)
                {
                    (pulses??=new()).Add(hit);
                    if(!hit.Health.Alive){RegisterDeath(id,nowTenths);break;}
                }
            if(registry.At(nowTenths).Count==0)activeStates.Remove(id);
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
            var ids=familyByMob.TryGetValue(key.Id,out var family)?family:new[]{key.Id};
            // Prepare every actor before mutating any incarnation in the group.
            var replacements=ids.Select(id=>
            {
                var member=instances[id];
                if(map.Health(id).Alive)throw new InvalidOperationException("Family respawn with living member");
                var rules=member.Rules;
                var actor=new MobActor(MapId,spawnPoint,member.Definition.Targeting,member.Definition.Pursuit,
                    rules.Steps,rules.AttackRange,rules.InitialThreat);
                ConfigureReposition(actor,member.Weapon);
                ConfigureWander(actor,member.Definition,member.Route);
                return (Id:id,Member:member,Actor:actor,Damage:CreateStrike(id,member.Definition,member.Weapon,rules));
            }).ToArray();
            foreach(var next in replacements)
            {
                map.ReplaceDeadMob(next.Id,next.Actor,next.Member.Rules.Timing,next.Damage,next.Member.Facing,impactPolicy);
                instances[next.Id]=next.Member with {Actor=next.Actor};
                if(breederClocks.TryGetValue(next.Id,out var birth))
                    breederClocks[next.Id]=birth with {BornAt=nowTenths,DiedAt=null};
                spawned.Add(next.Id);
            }
            respawns.Remove(key);
            dueById.Remove(key.Id);
        }
        return spawned.Count == 0 ? result : result with { RespawnedMobIds = spawned.AsReadOnly() };
    }

    public PlayerAttackAttempt Attack(TargetIdentity attacker, int id, int nowTenths)
    {
        normalAttackTick=nowTenths;
        return RegisterKill(id,nowTenths,map.TryPlayerAttack(attacker,id,nowTenths));
    }

    private bool AllowSupportSkills {get;}
    private bool AllowFriendlyPeers {get;}
    // Zone.c 281636: ordinary unmounted mover BodySize=50.
    // 312688–312699 and 308273–308283: the two native distance margins.
    private int? SupportRange(InstantMagicSkill skill,int sightRadius)
    {
        if(sightRadius is <=0 or >1_000_000||NativeObjectSkillRange.Resolve(skill.Range,1000) is not int range)return null;
        return Math.Min(range,sightRadius);
    }
    internal Outcome CheckSupport(TargetIdentity caster,TargetIdentity target,int now,InstantMagicSkill skill,int sightRadius,bool cooldown)
    {
        if(!AllowSupportSkills||!skill.AllowsSupportTarget(caster==target)||
            caster!=target&&!AllowFriendlyPeers||SupportRange(skill,sightRadius) is not int range||
            skill.Effects.Count>0&&mobSkillStatusRoll is null)return Outcome.Invalid;
        return map.CheckPlayerSupport(caster,target,now,range,cooldown);
    }
    internal Outcome ReserveSupport(TargetIdentity caster,TargetIdentity target,int now,InstantMagicSkill skill,int sightRadius)
    {
        var result=CheckSupport(caster,target,now,skill,sightRadius,true);
        return result==Outcome.Ok?map.ReservePlayerSupport(caster,target,now,SupportRange(skill,sightRadius)!.Value,
            Math.Max(1,skill.SwingTimeMs/100)):result;
    }
    internal int HealLivingPlayer(TargetIdentity target,int amount)=>map.HealLivingPlayer(target,amount);
    internal bool InFriendlyCircle(TargetIdentity caster,TargetIdentity peer,int now,int radius)=>
        AllowSupportSkills&&AllowFriendlyPeers&&map.CheckPlayerSupport(caster,peer,now,radius,false)==Outcome.Ok;
    internal int RollSupportState()=>mobSkillStatusRoll?.Invoke()??throw new InvalidOperationException("Missing state roll provider");

    // Field casts require the actual attack bitmap and an externally established
    // caster body size. Do not silently substitute movement visibility or mob size.
    private readonly bool allowFieldSkills;
    private readonly Func<PursuitPoint,PursuitPoint,bool?>? fieldAttackLine;
    private bool? FieldAttackLine(PursuitPoint from,PursuitPoint to)=>
        fieldAttackLine is not null?fieldAttackLine(from,to):
        navigation is EmuZoneBlockNavigation blocks?blocks.NativeAttackLine(MapId,from,to):null;

    internal Outcome CheckFieldMagic(TargetIdentity attacker,PursuitPoint center,int now,InstantMagicSkill skill,int? casterBodySize)
    {
        if(!allowFieldSkills||skill.FirstTarget!=SkillTargetKind.Spot||skill.LastTarget!=SkillTargetKind.Enemy||
            skill.AreaRadius<=0||skill.TargetNumber is <1 or >255||
            NativeFieldSkillRange.Resolve(skill.Range,casterBodySize) is not int range)return Outcome.Invalid;
        return map.CheckPlayerFieldSkill(attacker,center,now,range,FieldAttackLine);
    }

    internal Outcome ReserveFieldMagic(TargetIdentity attacker,PursuitPoint center,int now,InstantMagicSkill skill,int? casterBodySize)
    {
        var result=CheckFieldMagic(attacker,center,now,skill,casterBodySize);
        if(result!=Outcome.Ok)return result;
        return map.ReservePlayerFieldSkill(attacker,center,now,
            NativeFieldSkillRange.Resolve(skill.Range,casterBodySize)!.Value,
            Math.Max(1,skill.SwingTimeMs/100),FieldAttackLine);
    }

    internal IReadOnlyList<int>? SelectFieldMagicTargets(TargetIdentity attacker,PursuitPoint center,int now,InstantMagicSkill skill,Func<int,bool>? visibleTarget=null,Action<int,int>? observeCounts=null)
    {
        if(!allowFieldSkills||skill.FirstTarget!=SkillTargetKind.Spot||skill.LastTarget!=SkillTargetKind.Enemy)return null;
        return map.SelectPlayerFieldTargets(attacker,center,now,skill.AreaRadius,skill.TargetNumber,id=>
            instances.TryGetValue(id,out var slot)&&slot.Definition.Fightable&&slot.Definition.KillPermission is {User:true}&&
            slot.Definition.PlayerSide is 0 or 3&&visibleTarget?.Invoke(id)!=false&&
            (skill.IsPhysical||slot.Definition.MentalPower.HasValue&&slot.Definition.MagicResistance.HasValue)&&
            (skill.Effects.Count==0||slot.Definition.Resistance.HasValue&&mobSkillStatusRoll is not null),observeCounts);
    }

    internal object? SkillTargetToken(int id) => instances.TryGetValue(id,out var slot) ? slot.Actor : null;

    internal Outcome CheckMagic(TargetIdentity attacker,int id,int nowTenths,InstantMagicSkill skill)
    {
        if(!instances.TryGetValue(id,out var slot))return Outcome.Missing;
        if(skill.Effects.Count>0 &&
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
        CharacterClassStats stats,MagicWeaponPower weapon,PursuitPoint? fieldCenter=null,int damagePermille=1000)
    {
        int? ResolveBase()
        {
            if (!instances.TryGetValue(id,out var slot)) return null;
            // Read the authoritative free-stat effects at impact, just as
            // the existing equipment accuracy callback does. Do not mix
            // spent points with the captured natural class/weapon coefficients.
            var profile=playerAttack(attacker);
            if(skill.IsPhysical)
                return EmuZoneDamage.ResolvePhysicalSkill(new PhysicalAttackProfile(stats.Level,stats.Strength,weapon.Minimum,weapon.Maximum)
                    {Dexterity=stats.Dexterity,Aim=profile.Aim,FreeDamage=profile.FreeDamage,FreeAim=profile.FreeAim,AimRateDelta=profile.AimRateDelta,Abnormal=profile.Abnormal,Mastery=weapon.Mastery},EffectiveDefense(id,nowTenths),
                    skill.Minimum,skill.Maximum,skill.MinimumRate,skill.MaximumRate,skill.HitRate,
                    physicalRoll?.Invoke() ?? roll,physicalRoll?.Invoke() ?? roll);
            if(slot.Definition.MentalPower is not int men || slot.Definition.MagicResistance is not int mr) return null;
            mr=(int)Math.Max(0L,(long)mr-StateArgument(id,86,nowTenths));
            return EmuZoneDamage.ResolveMagicSkill(stats.Level,stats.Intelligence,weapon.Minimum,weapon.Maximum,
                slot.Definition.Level,men,mr,skill.Minimum,skill.Maximum,skill.MinimumRate,skill.MaximumRate,
                skill.HitRate,magicRoll?.Invoke() ?? roll,magicRoll?.Invoke(),
                stats.Dexterity,profile.Aim,slot.Definition.Dexterity ?? 0,slot.Definition.Evasion ?? 0,
                freeMagicDamage:profile.FreeMagicDamage,freeAim:profile.FreeAim,aimRateDelta:profile.AimRateDelta,
                attackerAbnormal:profile.Abnormal,mastery:weapon.Mastery);
        }
        int? Resolve()
        {
            int? damage=ResolveBase();
            return damage is >0?Math.Max(1,(int)((long)damage.Value*damagePermille/1000)):damage;
        }
        if(skill.Effects.Count>0 &&
            (!instances.TryGetValue(id,out var slowTarget)||slowTarget.Definition.Resistance is null||mobSkillStatusRoll is null))
            return new(Outcome.Invalid,null);
        var result=RegisterKill(id,nowTenths,map.ResolvePlayerSkillImpact(attacker,id,nowTenths,skill.AggroRate,Resolve));
        if(result.Hit is {Killed:false} hit&&mobSkillStatusRoll is {} draw)
        {
            var outcome=SkillStatusOutcome.None;
            ReinforcedMovement? forcedMotion=null;
            foreach(var effect in skill.Effects)
            {
                if(!effect.ShouldProc(draw()))continue;
                int resistance=instances[id].Definition.Resistance!.Value.ForSubDispelIndex(effect.SubDispelIndex);
                if(NativeAbnormalResistance.Resists(resistance,draw()))
                {
                    outcome|=SkillStatusOutcome.Resisted;
                    continue;
                }
                if(!activeStates.TryGetValue(id,out var registry))activeStates.Add(id,registry=new());
                if(registry.TryApply(effect,attacker,nowTenths,skill.EmpoweredKeepTimeMs))
                {
                    UpdateRates(id,nowTenths);
                    outcome|=SkillStatusOutcome.Applied;
                    if(effect.ForcedAction is {} action&&!registry.EntangleRestrictedAt(nowTenths)&&
                        Roster.Find(attacker) is {Alive:true,Eligible:true} caster)
                    {
                        var target=instances[id];
                        bool toward=action.Index is 79 or 109;
                        PursuitPoint? source=action.Index==109?fieldCenter:new PursuitPoint(caster.X,caster.Y);
                        int? body=target.Definition.AbsoluteSize is int size
                            ?(int)((long)size*50/1000):null;
                        if(source is {} center&&(!toward||body.HasValue)&&
                            ReinforcedMovement.Plan(MapId,target.Actor.Position,center,(int)action.Argument,
                                effect.KeepTimeMs,toward,body.GetValueOrDefault(),navigation,Math.Max(fineMovementMilliseconds,(long)nowTenths*100)) is {} plan&&
                            map.TryBeginMobReinforcedMovement(id,plan))
                            forcedMotion=plan;
                    }
                }
            }
            result=result with {Hit=hit with {SkillStatus=outcome,ForcedMotion=forcedMotion}};
        }
        return result;
    }

    private PlayerAttackAttempt RegisterKill(int id,int nowTenths,PlayerAttackAttempt result)
    {
        if(result.Hit?.Killed==true)RegisterDeath(id,nowTenths);
        return result;
    }
    private void RegisterDeath(int id,int nowTenths)
    {
        ClearPeriodicStates(id);
        if(breederClocks.TryGetValue(id,out var clock))breederClocks[id]=clock with {DiedAt=nowTenths};
        if(familyByMob.TryGetValue(id,out var family))
        {
            // mb_Routine: only the leader schedules the next family life, after
            // all members are gone. Its own birth/death stamps select the band.
            if(family.Any(member=>map.Health(member).Alive))return;
            int leader=family[0];
            long familyDue=breederClocks.ContainsKey(leader)?AdaptiveDue(leader,nowTenths):
                (long)nowTenths+instances[leader].Rules.RespawnDelayTenths+1;
            if(dueById.TryAdd(leader,familyDue))respawns.Add((familyDue,leader));
            return;
        }
        if (breederClocks.ContainsKey(id)||instances[id].Rules.RespawnDelayTenths > 0)
        {
            long due = breederClocks.ContainsKey(id)?AdaptiveDue(id,nowTenths):(long)nowTenths+instances[id].Rules.RespawnDelayTenths;
            dueById.Add(id, due);
            respawns.Add((due, id));
        }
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
        if(familyByMob.TryGetValue(id,out var family))
        {
            // Removing a breeder explicitly invalidates its whole group and timer.
            foreach(int member in family)familyByMob.Remove(member);
            foreach(int member in family)RemoveSingleMob(member);
            return true;
        }
        return RemoveSingleMob(id);
    }
    private bool RemoveSingleMob(int id)
    {
        if (!map.RemoveMob(id)) return false;
        if (!instances.Remove(id)) throw new InvalidOperationException("Catalogue map invariant broken");
        breederClocks.Remove(id);
        ClearPeriodicStates(id);
        if (dueById.Remove(id, out long due)) respawns.Remove((due, id));
        return true;
    }
}
