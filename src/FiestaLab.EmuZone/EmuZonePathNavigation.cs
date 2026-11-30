using FiestaLab.Core;

namespace FiestaLab.EmuZone;

// Opt-in A* on M018's packed static movement grid. No full-map node allocation.
// Four-connected tile graph, deterministic tie breaks, no diagonal corner shortcuts.
public sealed class EmuZonePathNavigation : IMobBudgetNavigation
{
    private readonly EmuZoneBlockNavigation terrain;
    public int MaxExpanded { get; }
    public int MaxFrameSearches { get; }
    public int MaxFrameExpanded { get; }
    private bool frame;
    private MobPathFrameStats stats;
    public void BeginFrame(int mapId)
    {
        if (mapId != terrain.MapId || frame) throw new InvalidOperationException("Invalid path frame");
        frame = true;
        stats = default;
    }
    public MobPathFrameStats EndFrame(int mapId)
    {
        if (mapId != terrain.MapId || !frame) throw new InvalidOperationException("Invalid path frame");
        frame = false;
        return stats;
    }
    public EmuZonePathNavigation(EmuZoneBlockNavigation terrain, int maxExpanded = 512,
        int maxFrameSearches = 8, int? maxFrameExpanded = null)
    {
        this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
        if (maxExpanded is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(maxExpanded));
        MaxExpanded = maxExpanded;
        if (maxFrameSearches is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(maxFrameSearches));
        MaxFrameSearches = maxFrameSearches;
        MaxFrameExpanded = maxFrameExpanded ?? Math.Max(2048, maxExpanded);
        if (MaxFrameExpanded < maxExpanded || MaxFrameExpanded > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(maxFrameExpanded));
    }
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) =>
        terrain.CanTraverse(mapId, from, to);

    public bool? AttackLine(int mapId, PursuitPoint from, PursuitPoint to) =>
        terrain.AttackLine(mapId, from, to);

    private static PursuitPoint Tile(PursuitPoint p) => new(p.X * 4 / 25, p.Y * 4 / 25);
    private static PursuitPoint Center(PursuitPoint tile) =>
        new((tile.X * 25 + 12) / 4, (tile.Y * 25 + 12) / 4);
    private static int Distance(PursuitPoint a, PursuitPoint b) =>
        Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    public IReadOnlyList<PursuitPoint>? FindPath(int mapId, PursuitPoint from, PursuitPoint destination)
        => Search(mapId, from, destination).Path;

    public MobPathSearch Search(int mapId, PursuitPoint from, PursuitPoint destination)
    {
        if (mapId != terrain.MapId) return new(MobPathStatus.InvalidEndpoint, null, 0);
        if (frame)
        {
            stats = stats with { Requests = stats.Requests + 1 };
            // Reserve a whole per-search allowance, then charge only actual expansions.
            if (stats.Searches >= MaxFrameSearches || MaxFrameExpanded - stats.Expanded < MaxExpanded)
            {
                stats = stats with { Deferred = stats.Deferred + 1 };
                return new(MobPathStatus.MapBudgetDeferred, null, 0);
            }
        }
        var result = SearchCore(mapId, from, destination);
        if (frame) stats = stats with { Searches = stats.Searches + 1, Expanded = stats.Expanded + result.Expanded };
        return result;
    }

    private MobPathSearch SearchCore(int mapId, PursuitPoint from, PursuitPoint destination)
    {
        if (!CanTraverse(mapId, from, from) || !CanTraverse(mapId, destination, destination))
            return new(MobPathStatus.InvalidEndpoint, null, 0);
        if (CanTraverse(mapId, from, destination)) return new(MobPathStatus.Found, new[] { destination }, 0);
        var start = Tile(from);
        var goal = Tile(destination);
        var open = new PriorityQueue<(PursuitPoint Tile, int Cost), (int F, int H, int Order)>();
        var cost = new Dictionary<PursuitPoint, int> { [start] = 0 };
        var parent = new Dictionary<PursuitPoint, PursuitPoint>();
        var closed = new HashSet<PursuitPoint>();
        int order = 0;
        int h = Distance(start, goal);
        open.Enqueue((start, 0), (h, h, order++));
        int expanded = 0;
        while (open.TryDequeue(out var current, out _))
        {
            if (cost[current.Tile] != current.Cost || closed.Contains(current.Tile)) continue;
            if (expanded == MaxExpanded) return new(MobPathStatus.SearchBudgetExhausted, null, expanded);
            closed.Add(current.Tile);
            expanded++;
            if (current.Tile == goal)
            {
                var path = new List<PursuitPoint>();
                for (var p = goal; p != start; p = parent[p])
                    path.Add(p == goal ? destination : Center(p));
                path.Reverse();
                return new(MobPathStatus.Found, path.AsReadOnly(), expanded);
            }
            var t = current.Tile;
            Visit(new(t.X + 1, t.Y));
            Visit(new(t.X, t.Y + 1));
            Visit(new(t.X - 1, t.Y));
            Visit(new(t.X, t.Y - 1));

            void Visit(PursuitPoint next)
            {
                if ((uint)next.X >= (uint)terrain.WidthTiles ||
                    (uint)next.Y >= (uint)terrain.HeightTiles || closed.Contains(next)) return;
                int g = current.Cost + 1;
                if (cost.TryGetValue(next, out int old) && old <= g) return;
                var a = t == start ? from : Center(t);
                var b = next == goal ? destination : Center(next);
                if (!CanTraverse(mapId, a, b)) return;
                cost[next] = g;
                parent[next] = t;
                int estimate = Distance(next, goal);
                open.Enqueue((next, g), (g + estimate, estimate, order++));
            }
        }
        return new(MobPathStatus.NoRoute, null, expanded); // Exhausted this tile graph, not retail proof.
    }
}
