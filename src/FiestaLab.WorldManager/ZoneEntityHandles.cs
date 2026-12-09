namespace FiestaLab.WorldManager;

// One instance per runtime map, serial owner. NA2016 object type is encoded by handle range.
// Zero is deliberately unused by this P1 codec; no reuse until the map registry is discarded.
public sealed class ZoneEntityHandles
{
    private readonly Dictionary<int, ushort> mobs = new();
    private readonly Dictionary<int, ushort> npcs = new();
    private readonly Dictionary<ushort, int> reverseMobs = new();
    private readonly Dictionary<ushort, int> reverseNpcs = new();

    private readonly Dictionary<long, ushort> itemDrops = new();

    public ushort? Drop(long runtimeId)
    {
        if (runtimeId <= 0) return null;
        if (itemDrops.TryGetValue(runtimeId, out ushort handle)) return handle;
        int next = 10500 + itemDrops.Count;
        if (next > 13499) return null;
        itemDrops.Add(runtimeId, (ushort)next);
        return (ushort)next;
    }

    public ushort? Mob(int runtimeId) => Allocate(runtimeId, mobs, reverseMobs, 1, 7999);
    public ushort? Npc(int rowId) => Allocate(rowId, npcs, reverseNpcs, 17084, 17339);
    public int? ResolveMob(ushort handle) => reverseMobs.TryGetValue(handle, out int id) ? id : null;
    public int? ResolveNpc(ushort handle) => reverseNpcs.TryGetValue(handle, out int id) ? id : null;

    private static ushort? Allocate(int id, Dictionary<int, ushort> forward,
        Dictionary<ushort, int> reverse, int first, int last)
    {
        if (id <= 0) return null;
        if (forward.TryGetValue(id, out ushort existing)) return existing;
        int next = first + forward.Count;
        if (next > last) return null;
        ushort handle = (ushort)next;
        forward.Add(id, handle);
        reverse.Add(handle, id);
        return handle;
    }
}
