namespace FiestaLab.WorldManager;

// One instance per runtime map, serial owner. NA2016 object type is encoded by handle range.
// Zero is unused. Mob/NPC handles stay stable for the map lifetime; item handles recycle after pickup.
public sealed class ZoneEntityHandles
{
    private readonly Dictionary<int, ushort> mobs = new();
    private readonly Dictionary<int, ushort> npcs = new();
    private readonly Dictionary<ushort, int> reverseMobs = new();
    private readonly Dictionary<ushort, int> reverseNpcs = new();

    private readonly Dictionary<long, ushort> itemDrops = new();
    private readonly HashSet<ushort> usedDrops = new();
    private int nextDrop = 10500;

    public ushort? Drop(long runtimeId)
    {
        if (runtimeId <= 0) return null;
        if (itemDrops.TryGetValue(runtimeId, out ushort handle)) return handle;
        // Prefer unused handles in protocol order; recycle only retired drops.
        for (int i = 0; i < 3000; i++)
        {
            ushort next = (ushort)nextDrop;
            nextDrop = nextDrop == 13499 ? 10500 : nextDrop + 1;
            if (!usedDrops.Add(next)) continue;
            itemDrops.Add(runtimeId, next);
            return next;
        }
        return null;
    }

    // Keep out-of-sight drops allocated while they still exist.
    public void RetireMissingDrops(Func<long, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        foreach (long id in itemDrops.Keys.Where(id => !exists(id)).ToArray()) RetireDrop(id);
    }

    public void RetireDrop(long runtimeId)
    {
        if (itemDrops.Remove(runtimeId, out ushort handle)) usedDrops.Remove(handle);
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
