using FiestaLab.Core;
using FiestaLab.EmuZone;

namespace FiestaLab.Content;

// Explicit host conversion policy. No silent guess about NA2016 units or strength.
public readonly record struct MobRuntimeRules(int Strength, int AttackRange, MobStepBudget Steps,
    MobStrikeTiming Timing, int InitialThreat, bool DropSyntheticToken = false);

// Single-owner composition of the immutable SHN catalogues and the newer map combat simulation.
// Keep definitions shared; create independent runtime state for each spawn.
public sealed class CatalogCombatMap
{
    private readonly MobCatalog mobs;
    private readonly MobWeaponCatalog weapons;
    private readonly Func<MobDefinition, MobAttackDefinition, MobRuntimeRules> runtime;
    private readonly Func<TargetIdentity, PhysicalDefenseProfile> playerDefense;
    private readonly IMobNavigation navigation;
    private readonly int roll;
    private readonly MapCombatSimulation map;
    private readonly Dictionary<int, (MobDefinition Definition, MobAttackDefinition Weapon, MobActor Actor)> instances = new();
    public int MapId => map.MapId;
    public int MobCount => map.MobCount;
    public int DropCount => map.DropCount;
    public MapCombatRoster Roster => map.Roster;

    public CatalogCombatMap(int mapId, int bucketSize, MobCatalog mobs, MobWeaponCatalog weapons,
        IMobNavigation navigation, Func<int, PursuitPoint, PursuitPoint, bool> visible,
        Func<TargetIdentity, PlayerAttackRules?> playerRules,
        Func<TargetIdentity, PhysicalAttackProfile> playerAttack,
        Func<TargetIdentity, PhysicalDefenseProfile> playerDefense,
        Func<MobDefinition, MobAttackDefinition, MobRuntimeRules> runtime, int rollPermille)
    {
        this.mobs = mobs ?? throw new ArgumentNullException(nameof(mobs));
        this.weapons = weapons ?? throw new ArgumentNullException(nameof(weapons));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        this.playerDefense = playerDefense ?? throw new ArgumentNullException(nameof(playerDefense));
        ArgumentNullException.ThrowIfNull(playerRules);
        ArgumentNullException.ThrowIfNull(playerAttack);
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        roll = rollPermille;
        var attacks = new EmuZonePlayerAttackResolver(playerRules, playerAttack,
            id => instances[id].Definition.Defense, roll);
        map = new MapCombatSimulation(mapId, bucketSize, new EmuZoneTargeting(), navigation, visible, attacks);
    }

    public void Spawn(int id, string name, PursuitPoint position, int facing = 0)
    {
        if (id <= 0 || instances.ContainsKey(id)) throw new ArgumentException("Invalid or duplicate mob handle");
        var mob = mobs.Get(name);
        if (!mob.Fightable || mob.Targeting.DetectCode is < 0 or > 2 ||
            mob.Targeting.DetectRange > 1_000_000 || mob.Targeting.CutDistance > 1_000_000)
            throw new ArgumentException("Unsupported combat mob");
        var weapon = weapons.NormalAgainstPlayer(mob.Name);
        if (weapon is null || weapon.HitType != 0)
            throw new ArgumentException("No supported normal physical attack");
        var rules = runtime(mob, weapon);
        var profile = MobPhysicalStrikeProfiles.Create(mob, weapon, rules.Strength);
        var actor = new MobActor(MapId, position, mob.Targeting, mob.Pursuit,
            rules.Steps, rules.AttackRange, rules.InitialThreat);
        if (!navigation.CanTraverse(MapId, position, position))
            throw new ArgumentException("Blocked spawn position");
        var strike = new EmuZonePhysicalStrike(profile, playerDefense, roll);
        map.AddMob(id, actor, rules.Timing, strike, facing, mob.MaxHp,
            new MapMobReward(mob.Experience, rules.DropSyntheticToken));
        instances.Add(id, (mob, weapon, actor));
    }

    public MobDefinition Definition(int id) => instances[id].Definition;
    public MobAttackDefinition Weapon(int id) => instances[id].Weapon;
    public PursuitPoint Position(int id) => instances[id].Actor.Position;
    public MapMobHealth Health(int id) => map.Health(id);
    public MapCombatTick Tick(int nowTenths) => map.Tick(nowTenths);
    public PlayerAttackAttempt Attack(TargetIdentity attacker, int id, int nowTenths) =>
        map.TryPlayerAttack(attacker, id, nowTenths);
    public MapLootDrop? FindDrop(long id) => map.FindDrop(id);
    public Outcome TryLoot(long id, TargetIdentity collector, int range) => map.TryLoot(id, collector, range);
    public bool ExpireDrop(long id) => map.ExpireDrop(id);
    public bool RemoveMob(int id)
    {
        if (!map.RemoveMob(id)) return false;
        if (!instances.Remove(id)) throw new InvalidOperationException("Catalogue map invariant broken");
        return true;
    }
}
