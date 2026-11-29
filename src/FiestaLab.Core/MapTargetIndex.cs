namespace FiestaLab.Core;

// One immutable snapshot per map/tick. Reuse for all mobs on that map.
// The broad-phase envelope covers the pinned selector's offset sight circle.
// A replacement targeting module must honor this envelope contract or use full candidates.
public sealed class MapTargetIndex
{
    private const int Limit = 1_000_000;
    private readonly int mapId, cellSize;
    private readonly TargetCandidate[] players;
    private readonly Dictionary<(int X, int Y), List<int>> buckets = new();
    private readonly Dictionary<TargetIdentity, int> byId = new();
    public int MapId => mapId;
    public int CandidateCount => players.Length;
    public int BucketCount => buckets.Count;

    public TargetCandidate? Find(TargetIdentity id) => byId.TryGetValue(id, out int i) ? players[i] : null;

    private static bool Valid(int x, int y) => x is >= -Limit and <= Limit && y is >= -Limit and <= Limit;
    private int CellOf(int value)
    {
        int q = value / cellSize;
        return value % cellSize < 0 ? q - 1 : q;
    }

    public MapTargetIndex(int mapId, int cellSize, IEnumerable<TargetCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (mapId <= 0 || cellSize is < 1 or > Limit) throw new ArgumentOutOfRangeException(nameof(cellSize));
        this.mapId = mapId;
        this.cellSize = cellSize;
        var local = new List<TargetCandidate>();
        var handles = new HashSet<ushort>();
        foreach (var c in candidates)
        {
            if (c.MapId != mapId) continue;
            if (c.Id.Handle == 0 || c.Id.Session <= 0 || !Valid(c.X, c.Y) || !handles.Add(c.Id.Handle))
                throw new ArgumentException("Invalid or duplicate map candidate");
            if (!c.Alive || !c.Eligible) continue;
            int i = local.Count;
            local.Add(c);
            byId.Add(c.Id, i);
            var key = (CellOf(c.X), CellOf(c.Y));
            if (!buckets.TryGetValue(key, out var list)) buckets.Add(key, list = new());
            list.Add(i);
        }
        players = local.ToArray();
    }

    public TargetingFrame BuildFrame(int x, int y, int facing, bool alive,
        MobTargetingProfile profile, int nowTenths, IReadOnlyList<AggroEntry> hate, bool includeSight = true)
    {
        ArgumentNullException.ThrowIfNull(hate);
        if (!Valid(x, y) || profile.DetectRange is < 0 or > Limit)
            throw new ArgumentException("Invalid scan envelope");
        var selected = new HashSet<int>();
        // Include all current hate targets by exact session identity regardless of distance.
        // The selector, not this index, decides whether distance or timeout removes them.
        foreach (var h in hate)
            if (byId.TryGetValue(h.Id, out int i)) selected.Add(i);

        if (includeSight && alive && profile.DetectCode == 1 && profile.DetectRange > 0)
        {
            // Offset <= range; two times range plus rounding margin is conservative.
            int reach = 2 * profile.DetectRange + 2;
            int left = Math.Max(-Limit, x - reach), right = Math.Min(Limit, x + reach);
            int bottom = Math.Max(-Limit, y - reach), top = Math.Min(Limit, y + reach);
            int minX = CellOf(left), maxX = CellOf(right), minY = CellOf(bottom), maxY = CellOf(top);
            void Add(List<int> indices)
            {
                foreach (int i in indices)
                {
                    var c = players[i];
                    if (c.X >= left && c.X <= right && c.Y >= bottom && c.Y <= top) selected.Add(i);
                }
            }
            long area = (long)(maxX - minX + 1) * (maxY - minY + 1);
            // Large sparse windows: never enumerate billions of empty buckets.
            if (area <= buckets.Count)
            {
                for (int cx = minX; cx <= maxX; cx++)
                    for (int cy = minY; cy <= maxY; cy++)
                        if (buckets.TryGetValue((cx, cy), out var list)) Add(list);
            }
            else
            {
                foreach (var (key, list) in buckets)
                    if (key.X >= minX && key.X <= maxX && key.Y >= minY && key.Y <= maxY) Add(list);
            }
        }
        // Preserve original order: equal-distance selection depends on iteration order.
        var ordered = selected.ToArray();
        Array.Sort(ordered);
        var result = ordered.Select(i => players[i]).ToArray();
        return new(mapId, x, y, facing, alive, profile, nowTenths, Array.AsReadOnly(result),
            Array.AsReadOnly(hate.ToArray()));
    }
}
