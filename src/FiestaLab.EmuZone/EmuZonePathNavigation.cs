using FiestaLab.Core;

namespace FiestaLab.EmuZone;

// Opt-in A* on M018's packed static movement grid. No full-map node allocation.
// Four-connected tile graph, deterministic tie breaks, no diagonal corner shortcuts.
public sealed class EmuZonePathNavigation : IMobPathNavigation
{
    private readonly EmuZoneBlockNavigation terrain;
    public int MaxExpanded { get; }
    public EmuZonePathNavigation(EmuZoneBlockNavigation terrain, int maxExpanded = 512)
    {
        this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
        if (maxExpanded is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(maxExpanded));
        MaxExpanded = maxExpanded;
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
    {
        if (!CanTraverse(mapId, from, from) || !CanTraverse(mapId, destination, destination)) return null;
        if (CanTraverse(mapId, from, destination)) return new[] { destination };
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
        while (open.TryDequeue(out var current, out _) && expanded < MaxExpanded)
        {
            if (cost[current.Tile] != current.Cost || !closed.Add(current.Tile)) continue;
            expanded++;
            if (current.Tile == goal)
            {
                var path = new List<PursuitPoint>();
                for (var p = goal; p != start; p = parent[p])
                    path.Add(p == goal ? destination : Center(p));
                path.Reverse();
                return path.AsReadOnly();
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
        return null; // No route within budget, not proof of disconnected terrain.
    }
}
