namespace FiestaLab.Core;

public readonly record struct MapMobTick(int MobId, MobStrikeTick Result);
public sealed record MapCombatTick(int MapId, int TimeTenths, int IndexBuilds, int IndexedPlayers,
    IReadOnlyList<MapMobTick> Mobs);

// Single-owner simulation for one map. Callers own the clock and input ordering.
// A single immutable index is shared by all actors; impact checks use the live roster.
// Not wired to the persistent WorldDirectory or a network service.
public sealed class MapCombatSimulation
{
    private readonly SortedDictionary<int, (MobActor Actor, MobStrikeActor Strike, int Facing)> mobs = new();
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
    public void AddMob(int id, MobActor actor, MobStrikeTiming timing, IMobStrikeDamage damage, int facing = 0)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(actor);
        Facing(facing);
        if (id <= 0 || actor.MapId != MapId || mobs.ContainsKey(id) || owned.Contains(actor))
            throw new ArgumentException("Invalid or duplicate actor");
        var strike = new MobStrikeActor(actor, timing, damage);
        mobs.Add(id, (actor, strike, facing));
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
        mobs[id] = (entry.Actor, entry.Strike, facing);
    }
    // This registers a trusted incoming threat event, not damage to mob HP.
    public void ObserveDamage(int mobId, TargetIdentity attacker, int damage, int ratePermille, int nowTenths)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths < lastTick || nowTenths < lastEvent ||
            Roster.Find(attacker) is not TargetCandidate c || !c.Alive || !c.Eligible)
            throw new ArgumentException("Invalid threat event");
        mobs[mobId].Actor.ObserveDamage(attacker, damage, ratePermille, nowTenths);
        lastEvent = nowTenths;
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
                    visible, entry.Facing, nowTenths));
            return new(MapId, nowTenths, 1, index.CandidateCount, Array.AsReadOnly(results));
        }
        finally { running = false; }
    }
}
