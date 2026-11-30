using FiestaLab.Core;
namespace FiestaLab.Content;

public readonly record struct CombatRoute(int CharacterId, int MapId, TargetIdentity Identity);
public readonly record struct CombatCharacterState(CombatRoute Route, PursuitPoint Position, MapPlayerState State);

// Single trusted owner. Factory constructs fresh, optionally populated maps on demand.
public sealed class CatalogCombatWorld
{
    private readonly Func<int, CatalogCombatMap> factory;
    private readonly HashSet<int> registered = new();
    private readonly SortedDictionary<int, CatalogCombatMap> loaded = new();
    private readonly Dictionary<int, CombatRoute> routes = new();
    private readonly Dictionary<int, int> lastMove = new();
    private long generation;
    private int lastTick = -1, lastEvent = -1;
    private bool ticking;
    public CatalogCombatWorld(Func<int, CatalogCombatMap> factory) =>
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public int RegisteredCount => registered.Count;
    public int LoadedCount => loaded.Count;
    public int PlayerCount => routes.Count;
    public int ActiveMapCount => loaded.Values.Count(m => m.Roster.Count != 0);
    public bool IsLoaded(int id) => loaded.ContainsKey(id);
    public bool IsRegistered(int id) => registered.Contains(id);
    internal int NowTenths => Math.Max(0, Math.Max(lastTick, lastEvent));
    internal int[] ConnectedCharacterIds()
    {
        OutsideTick();
        return routes.Keys.OrderBy(id => id).ToArray();
    }
    public CombatRoute? RouteOf(int characterId) => routes.TryGetValue(characterId, out var route) ? route : null;
    private void OutsideTick()
    {
        if (ticking) throw new InvalidOperationException("Reentrant world operation");
    }
    private bool Current(CombatRoute route) =>
        routes.TryGetValue(route.CharacterId, out var current) && current == route;
    private CatalogCombatMap Prepare(int mapId, out bool alreadyLoaded)
    {
        alreadyLoaded = loaded.TryGetValue(mapId, out var existing);
        if (existing is not null) return existing;
        var fresh = factory(mapId) ?? throw new InvalidOperationException("Null map factory result");
        if (fresh.MapId != mapId || fresh.Roster.Count != 0)
            throw new InvalidOperationException("Factory must supply a fresh requested map");
        return fresh;
    }
    public void Register(int mapId)
    {
        OutsideTick();
        if (mapId <= 0 || !registered.Add(mapId)) throw new ArgumentException("Invalid or duplicate map");
    }
    public Outcome Join(int characterId, int mapId, ushort handle, PursuitPoint arrival,
        int maxHp, long initialExperience = 0, int initialItems = 0)
    {
        OutsideTick();
        if (characterId <= 0 || !registered.Contains(mapId) || routes.ContainsKey(characterId) ||
            handle == 0 || maxHp <= 0 || initialExperience < 0 || initialItems is < 0 or > 10)
            return Outcome.Invalid;
        var identity = new TargetIdentity(handle, checked(generation + 1));
        var map = Prepare(mapId, out bool exists);
        var result = map.AcceptPlayer(identity, arrival,
            new(maxHp, maxHp, new(initialExperience, initialItems), true, 0));
        if (result != Outcome.Ok) return result;
        if (!exists) loaded.Add(mapId, map);
        routes.Add(characterId, new(characterId, mapId, identity));
        generation = identity.Session;
        return Outcome.Ok;
    }
    public CombatCharacterState Capture(CombatRoute route)
    {
        if (!Current(route)) throw new KeyNotFoundException("Stale or absent character route");
        var roster = loaded[route.MapId].Roster;
        var p = roster.Find(route.Identity) ?? throw new InvalidOperationException("Route invariant broken");
        return new(route, new(p.X,p.Y), roster.Capture(route.Identity));
    }
    internal CombatCharacterSnapshot CaptureSnapshot(CombatRoute route)
    {
        var p = Capture(route);
        return new CombatCharacterSnapshot
        {
            Version = 2, CharacterId = route.CharacterId, MapId = route.MapId,
            X = p.Position.X, Y = p.Position.Y, Hp = p.State.Hp, MaxHp = p.State.MaxHp,
            Experience = p.State.Progress.Experience, Items = p.State.Progress.Items,
            Eligible = p.State.Eligible,
            RemainingCooldown = Math.Max(0, p.State.NextAttack - NowTenths)
        };
    }

    internal Outcome RestoreSnapshot(CombatCharacterSnapshot snapshot, ushort handle)
    {
        OutsideTick();
        snapshot.Validate();
        if (handle == 0 || !registered.Contains(snapshot.MapId) ||
            routes.ContainsKey(snapshot.CharacterId)) return Outcome.Invalid;
        var identity = new TargetIdentity(handle, checked(generation + 1));
        var map = Prepare(snapshot.MapId, out bool exists);
        var state = new MapPlayerState(snapshot.Hp, snapshot.MaxHp,
            new(snapshot.Experience, snapshot.Items), snapshot.Eligible,
            checked(NowTenths + snapshot.RemainingCooldown));
        var result = map.AcceptPlayer(identity, new(snapshot.X, snapshot.Y), state);
        if (result != Outcome.Ok) return result;
        if (!exists) loaded.Add(snapshot.MapId, map);
        routes.Add(snapshot.CharacterId, new(snapshot.CharacterId, snapshot.MapId, identity));
        generation = identity.Session;
        return Outcome.Ok;
    }

    public Outcome Transfer(CombatRoute route, int destinationId, ushort handle, PursuitPoint arrival)
    {
        OutsideTick();
        if (!Current(route)) return Outcome.Missing;
        if (!registered.Contains(destinationId) || destinationId == route.MapId || handle == 0)
            return Outcome.Invalid;
        var source = loaded[route.MapId];
        var state = source.Roster.Capture(route.Identity);
        var identity = new TargetIdentity(handle, checked(generation + 1));
        var destination = Prepare(destinationId, out bool exists);
        var result = destination.AcceptPlayer(identity, arrival, state);
        if (result != Outcome.Ok) return result;
        if (!source.Roster.Remove(route.Identity))
        {
            destination.Roster.Remove(identity);
            throw new InvalidOperationException("Source route invariant broken");
        }
        if (!exists) loaded.Add(destinationId, destination);
        routes[route.CharacterId] = new(route.CharacterId, destinationId, identity);
        generation = identity.Session;
        return Outcome.Ok;
    }
    public bool Leave(CombatRoute route)
    {
        OutsideTick();
        if (!Current(route)) return false;
        if (!loaded[route.MapId].Roster.Remove(route.Identity))
            throw new InvalidOperationException("Route invariant broken");
        routes.Remove(route.CharacterId);
        lastMove.Remove(route.CharacterId);
        return true;
    }
    // Host invokes on the current simulation cycle. No accumulation of unused steps.
    // One successful step per character per tick, including after a map transfer.
    public Outcome Move(CombatRoute route, PursuitPoint target)
    {
        OutsideTick();
        if (!Current(route)) return Outcome.Missing;
        if (lastTick < 0 || lastEvent > lastTick) return Outcome.Invalid;
        if (lastMove.TryGetValue(route.CharacterId, out int previous) && previous == lastTick)
            return Outcome.Cooldown;
        var result = loaded[route.MapId].TryMove(route.Identity, target);
        if (result == Outcome.Ok)
        {
            lastMove[route.CharacterId] = lastTick;
            lastEvent = lastTick;
        }
        return result;
    }

    public PlayerAttackAttempt Attack(CombatRoute route, int mobId, int nowTenths)
    {
        OutsideTick();
        if (!Current(route)) return new(Outcome.Missing, null);
        if (nowTenths < 0 || nowTenths < lastTick || nowTenths < lastEvent)
            return new(Outcome.Invalid, null);
        var result = loaded[route.MapId].Attack(route.Identity, mobId, nowTenths);
        if (result.Outcome == Outcome.Ok) lastEvent = nowTenths;
        return result;
    }
    public Outcome Loot(CombatRoute route, long dropId, int range)
    {
        OutsideTick();
        return Current(route) ? loaded[route.MapId].TryLoot(dropId, route.Identity, range) : Outcome.Missing;
    }
    public MapMobHealth Health(int mapId, int mobId) => loaded[mapId].Health(mobId);
    public IReadOnlyList<MapCombatTick> Tick(int nowTenths)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths <= lastTick || nowTenths < lastEvent)
            throw new ArgumentException("Invalid world clock");
        lastTick = nowTenths;
        ticking = true;
        try
        {
            var results = new List<MapCombatTick>(loaded.Count);
            foreach (var map in loaded.Values) results.Add(map.Tick(nowTenths));
            return results.AsReadOnly();
        }
        finally { ticking = false; }
    }
}
