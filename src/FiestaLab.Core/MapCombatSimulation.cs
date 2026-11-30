namespace FiestaLab.Core;

public readonly record struct MapMobHealth(int Hp, int MaxHp)
{
    public bool Alive => Hp > 0;
}
public readonly record struct PlayerHitResult(int AppliedDamage, MapMobHealth Health, bool Killed);
public readonly record struct MapMobTick(int MobId, MobStrikeTick Result);
public sealed record MapCombatTick(int MapId, int TimeTenths, int IndexBuilds, int IndexedPlayers,
    IReadOnlyList<MapMobTick> Mobs);

// Single-owner simulation for one map. Callers own the clock and input ordering.
// A single immutable index is shared by all actors; impact checks use the live roster.
// Not wired to the persistent WorldDirectory or a network service.
public sealed class MapCombatSimulation
{
    private readonly SortedDictionary<int, (MobActor Actor, MobStrikeActor Strike, int Facing, MapMobHealth Health)> mobs = new();
    private readonly HashSet<MobActor> owned = new();
    private readonly IMobTargeting selector;
    private readonly IMobNavigation navigation;
    private readonly Func<int, PursuitPoint, PursuitPoint, bool> visible;
    private readonly int bucketSize;
    private int lastTick = -1, lastEvent = -1;
    private bool running;
    public MapCombatRoster Roster { get; }
    public int MobCount => mobs.Count;
    public int MapId => Roster.MapId;

    public MapCombatSimulation(int mapId, int bucketSize, IMobTargeting selector,
        IMobNavigation navigation, Func<int, PursuitPoint, PursuitPoint, bool> visible)
    {
        if (bucketSize is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(bucketSize));
        Roster = new(mapId);
        this.bucketSize = bucketSize;
        this.selector = selector ?? throw new ArgumentNullException(nameof(selector));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        this.visible = visible ?? throw new ArgumentNullException(nameof(visible));
    }
    private void OutsideTick()
    {
        if (running) throw new InvalidOperationException("Reentrant map operation");
    }
    private static void Facing(int facing)
    {
        if (facing is < 0 or >= 180) throw new ArgumentOutOfRangeException(nameof(facing));
    }
    public void AddMob(int id, MobActor actor, MobStrikeTiming timing, IMobStrikeDamage damage, int facing = 0, int maxHp = 100)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(actor);
        Facing(facing);
        if (id <= 0 || maxHp <= 0 || actor.MapId != MapId || mobs.ContainsKey(id) || owned.Contains(actor))
            throw new ArgumentException("Invalid or duplicate actor");
        var strike = new MobStrikeActor(actor, timing, damage);
        mobs.Add(id, (actor, strike, facing, new(maxHp, maxHp)));
        owned.Add(actor);
    }
    // Removal cancels future processing. A respawn must supply a fresh actor.
    public bool RemoveMob(int id)
    {
        OutsideTick();
        if (!mobs.Remove(id, out var entry)) return false;
        owned.Remove(entry.Actor);
        return true;
    }
    public void SetFacing(int id, int facing)
    {
        OutsideTick(); Facing(facing);
        var entry = mobs[id];
        mobs[id] = (entry.Actor, entry.Strike, facing, entry.Health);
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
        entry.Actor.ObserveDamage(attacker, damage, ratePermille, nowTenths);
        lastEvent = nowTenths;
    }
    public MapMobHealth Health(int mobId) => mobs[mobId].Health;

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
        entry.Actor.ObserveDamage(attacker, applied, ratePermille, nowTenths);
        mobs[mobId] = (entry.Actor, entry.Strike, entry.Facing, health);
        lastEvent = nowTenths;
        return new(applied, health, !health.Alive);
    }

    public MapCombatTick Tick(int nowTenths)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths <= lastTick || nowTenths < lastEvent)
            throw new ArgumentException("Invalid map tick");
        lastTick = nowTenths;
        if (mobs.Count == 0)
            return new(MapId, nowTenths, 0, 0, Array.Empty<MapMobTick>());
        running = true;
        try
        {
            var index = Roster.BuildIndex(bucketSize);
            var results = new MapMobTick[mobs.Count];
            int i = 0;
            foreach (var (id, entry) in mobs)
                results[i++] = new(id, entry.Strike.Tick(Roster, index, selector, navigation,
                    visible, entry.Facing, nowTenths, entry.Health.Alive));
            return new(MapId, nowTenths, 1, index.CandidateCount, Array.AsReadOnly(results));
        }
        finally { running = false; }
    }
}
