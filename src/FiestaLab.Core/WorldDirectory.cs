namespace FiestaLab.Core;

// P1: single-owner directory. No concurrent callers, no I/O, no wall-clock scheduler.
// Registered maps are cheap; loaded maps remain in memory until a future persistence layer.
public sealed class WorldDirectory
{
    private readonly HashSet<int> registered = new();
    private readonly Dictionary<int, World> loaded = new();
    private readonly Dictionary<int, int> playerMaps = new();
    private readonly SortedSet<int> active = new();

    public int RegisteredCount => registered.Count;
    public int LoadedCount => loaded.Count;
    public int ActiveMapCount => active.Count;
    public int PlayerCount => playerMaps.Count;

    public void Register(int mapId)
    {
        if (mapId <= 0 || !registered.Add(mapId))
            throw new ArgumentException("Invalid or duplicate map", nameof(mapId));
    }

    public bool IsLoaded(int mapId) => loaded.ContainsKey(mapId);
    public bool IsActive(int mapId) => active.Contains(mapId);
    public int? MapOf(int playerId) => playerMaps.TryGetValue(playerId, out var id) ? id : null;
    public long MapTick(int mapId) => GetLoaded(mapId).Tick;
    public PlayerState Player(int playerId) => GetLoaded(playerMaps[playerId]).Player(playerId);
    public MobState Mob(int mapId, int mobId) => GetLoaded(mapId).Mob(mobId);
    public bool HasDrop(int mapId, int mobId) => GetLoaded(mapId).HasDrop(mobId);

    private World GetLoaded(int mapId) =>
        loaded.TryGetValue(mapId, out var map) ? map : throw new InvalidOperationException("Map not loaded");

    public void Join(int mapId, int playerId, Cell position, int items = 0)
    {
        if (!registered.Contains(mapId)) throw new ArgumentException("Unknown map", nameof(mapId));
        if (playerMaps.ContainsKey(playerId)) throw new ArgumentException("Player already joined", nameof(playerId));
        bool existing = loaded.TryGetValue(mapId, out var map);
        map ??= new World();
        // Validate inside World before publishing a new map or route.
        map.Join(playerId, position, items);
        if (!existing) loaded.Add(mapId, map);
        playerMaps.Add(playerId, mapId);
        active.Add(mapId);
    }

    // Disconnect loses synthetic character state, as in P0. No transfer operation yet.
    public bool Leave(int playerId)
    {
        if (!playerMaps.TryGetValue(playerId, out var mapId)) return false;
        World map = GetLoaded(mapId);
        if (!map.Leave(playerId)) throw new InvalidOperationException("Routing invariant broken");
        playerMaps.Remove(playerId);
        if (!map.Active) active.Remove(mapId);
        return true;
    }

    public void Spawn(int mapId, int mobId, Cell position, int hp) => GetLoaded(mapId).Spawn(mobId, position, hp);
    public void Block(int mapId, Cell position) => GetLoaded(mapId).Block(position);
    public Outcome Move(int playerId, Cell target) =>
        playerMaps.TryGetValue(playerId, out var mapId) ? GetLoaded(mapId).Move(playerId, target) : Outcome.Missing;
    public Outcome Attack(int playerId, int mobId) =>
        playerMaps.TryGetValue(playerId, out var mapId) ? GetLoaded(mapId).Attack(playerId, mobId) : Outcome.Missing;
    public Outcome Loot(int playerId, int mobId) =>
        playerMaps.TryGetValue(playerId, out var mapId) ? GetLoaded(mapId).Loot(playerId, mobId) : Outcome.Missing;

    // A deterministic serial step over active maps, not all registered maps.
    public int AdvanceActive()
    {
        foreach (int id in active) GetLoaded(id).Advance();
        return active.Count;
    }
}
