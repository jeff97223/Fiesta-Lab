namespace FiestaLab.Core;

// P1: single-owner directory. No concurrent callers, no I/O, no wall-clock scheduler.
// Registered maps are cheap; loaded maps remain in memory until a future persistence layer.
public sealed class WorldDirectory
{
    private readonly Func<int, IAttackDamage>? damageFactory;
    public WorldDirectory(Func<int, IAttackDamage>? damageFactory = null) => this.damageFactory = damageFactory;
    private World CreateMap(int mapId) => new(damageFactory?.Invoke(mapId));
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

    public bool IsRegistered(int mapId) => registered.Contains(mapId);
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
        map ??= CreateMap(mapId);
        // Validate inside World before publishing a new map or route.
        map.Join(playerId, position, items);
        if (!existing) loaded.Add(mapId, map);
        playerMaps.Add(playerId, mapId);
        active.Add(mapId);
    }

    // Trusted server-side command, not a client teleport API. No external I/O.
    // Single owner: expected validation failures leave source, route and target unchanged.
    public Outcome Transfer(int playerId, int destinationId, Cell arrival)
    {
        if (!playerMaps.TryGetValue(playerId, out var sourceId)) return Outcome.Missing;
        if (!registered.Contains(destinationId) || destinationId == sourceId) return Outcome.Invalid;

        var source = GetLoaded(sourceId);
        bool exists = loaded.TryGetValue(destinationId, out var destination);
        destination ??= CreateMap(destinationId);
        var state = source.Player(playerId);
        long remaining = source.RemainingAttackCooldown(playerId);
        var result = destination.AcceptTransfer(playerId, state, arrival, remaining);
        if (result != Outcome.Ok) return result;

        // Source membership was already established; no concurrent mutation is allowed.
        if (!source.Leave(playerId))
        {
            destination.Leave(playerId);
            throw new InvalidOperationException("Routing invariant broken");
        }
        if (!exists) loaded.Add(destinationId, destination);
        playerMaps[playerId] = destinationId;
        active.Add(destinationId);
        if (!source.Active) active.Remove(sourceId);
        return Outcome.Ok;
    }

    internal CharacterSnapshot Capture(int playerId)
    {
        int mapId = playerMaps[playerId];
        World map = GetLoaded(mapId);
        var p = map.Player(playerId);
        return new CharacterSnapshot
        {
            Version = 1, CharacterId = playerId, MapId = mapId,
            X = p.Position.X, Y = p.Position.Y, Experience = p.Experience,
            Items = p.Items, Cooldown = map.RemainingAttackCooldown(playerId)
        };
    }

    internal Outcome Restore(CharacterSnapshot s)
    {
        s.Validate();
        if (!registered.Contains(s.MapId) || playerMaps.ContainsKey(s.CharacterId)) return Outcome.Invalid;
        bool exists = loaded.TryGetValue(s.MapId, out var map);
        map ??= CreateMap(s.MapId);
        var result = map.AcceptTransfer(s.CharacterId, new PlayerState(new(s.X, s.Y), s.Experience, s.Items),
            new(s.X, s.Y), s.Cooldown);
        if (result != Outcome.Ok) return result;
        if (!exists) loaded.Add(s.MapId, map);
        playerMaps.Add(s.CharacterId, s.MapId);
        active.Add(s.MapId);
        return Outcome.Ok;
    }

    // Disconnect loses synthetic character state, as in P0.
    public bool Leave(int playerId)
    {
        if (!playerMaps.TryGetValue(playerId, out var mapId)) return false;
        World map = GetLoaded(mapId);
        if (!map.Leave(playerId)) throw new InvalidOperationException("Routing invariant broken");
        playerMaps.Remove(playerId);
        if (!map.Active) active.Remove(mapId);
        return true;
    }

    public void Spawn(int mapId, int mobId, Cell position, int hp, int experienceReward = 5) =>
        GetLoaded(mapId).Spawn(mobId, position, hp, experienceReward);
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
