using System.Buffers.Binary;
using System.Text;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Initial P1 standing/living entity display. Runtime and catalogue IDs are not protocol handles.
// The trusted host supplies collision-free, stable map-local handle allocation.
public static class ZoneSightCodec
{
    public const int ElementSize = 149;
    public const int BatchSize = 28;
    private sealed record Entry(ushort Handle, int DefinitionId, int X, int Y, byte Direction, string? GateMap);

    public static IReadOnlyList<FiestaPacket> EncodeMobs(IReadOnlyList<VisibleMob> mobs,
        ushort viewerHandle, Func<int, ushort?> resolveHandle)
        => Encode(mobs, viewerHandle, resolveHandle, null, null, null, null);

    // All NPCs on the selected map, ordinary uniquely resolved gates only.
    // The combined call checks collisions across mobs and NPCs.
    public static IReadOnlyList<FiestaPacket> Encode(IReadOnlyList<VisibleMob> mobs,
        ushort viewerHandle, Func<int, ushort?> resolveMobHandle, string? mapName,
        NpcPortalCatalog? catalog, MobCatalog? definitions, Func<int, ushort?>? resolveNpcHandle)
    {
        ArgumentNullException.ThrowIfNull(mobs);
        ArgumentNullException.ThrowIfNull(resolveMobHandle);
        if (viewerHandle is 0 or ushort.MaxValue) throw new InvalidDataException("Invalid viewer");
        var handles = new HashSet<ushort> { viewerHandle, 0, ushort.MaxValue };
        var runtimeIds = new HashSet<int>();
        var entries = new List<Entry>();
        ushort Claim(ushort? handle)
        {
            if (handle is null || !handles.Add(handle.Value))
                throw new InvalidDataException("Invalid or colliding visible entity handle");
            return handle.Value;
        }
        foreach (var mob in mobs)
        {
            if (mob.RuntimeId <= 0 || !runtimeIds.Add(mob.RuntimeId))
                throw new InvalidDataException("Invalid or duplicate monster identity");
            entries.Add(new(Claim(resolveMobHandle(mob.RuntimeId)), mob.DefinitionId,
                mob.Position.X, mob.Position.Y, 0, null));
        }
        if (catalog is not null || mapName is not null || definitions is not null || resolveNpcHandle is not null)
        {
            if (catalog is null || definitions is null || resolveNpcHandle is null || mapName is null ||
                !catalog.Maps.Any(m => string.Equals(m.MapName, mapName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Missing authoritative NPC map data");
            var gates = catalog.Gates.ToDictionary(g => g.Npc.RowId);
            foreach (var npc in catalog.Npcs.Where(n => string.Equals(n.Map,mapName,StringComparison.OrdinalIgnoreCase)))
            {
                string? destination = null;
                if (npc.Role.EndsWith("Gate", StringComparison.OrdinalIgnoreCase))
                {
                    if (!gates.TryGetValue(npc.RowId, out var gate)) continue;
                    destination = gate.Link.ClientMap;
                }
                // Refuse missing definitions instead of guessing an entity model.
                int definitionId = definitions.Get(npc.MobName).Id;
                // Reviewed NA2016 NPC.txt mixes signed and unsigned degree values
                // (-180 through 354, including 215 in RouN). Keep the existing
                // provisional half-degree-pair projection over the full positive cycle.
                if (npc.Direct is < -180 or > 359)
                    throw new InvalidDataException("Unsupported NPC direction");
                int direction = npc.Direct / 2;
                if (direction < 0) direction += 180;
                entries.Add(new(Claim(resolveNpcHandle(npc.RowId)), definitionId,
                    npc.Position.X, npc.Position.Y, (byte)direction, destination));
            }
        }
        var packets = new List<FiestaPacket>();
        foreach (var batch in entries.Chunk(BatchSize))
        {
            var body = new byte[1 + batch.Length * ElementSize];
            body[0] = (byte)batch.Length;
            for (int i = 0; i < batch.Length; i++)
            {
                var e = batch[i];
                if (e.DefinitionId is < 0 or >= ushort.MaxValue || e.X < 0 || e.Y < 0)
                    throw new InvalidDataException("Invalid entity definition or position");
                var item = body.AsSpan(1 + i * ElementSize, ElementSize);
                BinaryPrimitives.WriteUInt16LittleEndian(item, e.Handle);
                item[2] = 2;
                BinaryPrimitives.WriteUInt16LittleEndian(item[3..], (ushort)e.DefinitionId);
                BinaryPrimitives.WriteUInt32LittleEndian(item[5..], (uint)e.X);
                BinaryPrimitives.WriteUInt32LittleEndian(item[9..], (uint)e.Y);
                item[13] = e.Direction;
                if (e.GateMap is string destination)
                {
                    if (destination.Length is < 1 or > 12 || !destination.All(char.IsAsciiLetterOrDigit))
                        throw new InvalidDataException("Invalid gate destination");
                    item[14] = 1;
                    Encoding.ASCII.GetBytes(destination.AsSpan(), item.Slice(15,12));
                    item[51] = 8; // observed gate flag byte 36
                }
                item[147] = 2; // not in a Kingdom Quest
            }
            packets.Add(new FiestaPacket(0x1C09, body));
        }
        // A newly visible mob's active state follows its brief object record.
        // The first entries correspond to mobs in their original input order.
        for(int i=0;i<mobs.Count;i++)
        {
            if(mobs[i].Slow is {} slow)
            {
                ushort handle=entries[i].Handle;
                packets.Add(ZoneAbnormalStateCodec.Set(handle,slow.StateIndex));
                packets.Add(ZoneAbnormalStateCodec.Brief(handle,slow.StateIndex,
                    ZoneAbnormalStateCodec.RemainingMilliseconds(mobs[i].SlowRemainingTicks),slow.Strength));
            }
            if(mobs[i].Bleed is {} bleed)
            {
                ushort handle=entries[i].Handle;
                packets.Add(ZoneAbnormalStateCodec.Set(handle,bleed.StateIndex));
                packets.Add(ZoneAbnormalStateCodec.Brief(handle,bleed.StateIndex,
                    ZoneAbnormalStateCodec.RemainingMilliseconds(mobs[i].BleedRemainingTicks),bleed.Strength));
            }
            if(mobs[i].ArmourBreak is {} armour)
            {
                ushort handle=entries[i].Handle;
                packets.Add(ZoneAbnormalStateCodec.Set(handle,armour.StateIndex));
                packets.Add(ZoneAbnormalStateCodec.Brief(handle,armour.StateIndex,
                    ZoneAbnormalStateCodec.RemainingMilliseconds(mobs[i].ArmourBreakRemainingTicks),armour.Strength));
            }
            if(mobs[i].Poison is {} poison)
            {
                ushort handle=entries[i].Handle;
                packets.Add(ZoneAbnormalStateCodec.Set(handle,poison.StateIndex));
                packets.Add(ZoneAbnormalStateCodec.Brief(handle,poison.StateIndex,
                    ZoneAbnormalStateCodec.RemainingMilliseconds(mobs[i].PoisonRemainingTicks),poison.Strength));
            }
        }
        return packets.AsReadOnly();
    }
}
