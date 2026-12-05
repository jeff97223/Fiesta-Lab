using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Initial P1 standing/living monster display. Runtime IDs are not protocol handles.
// The trusted host supplies its own collision-free map-local handle allocation.
public static class ZoneSightCodec
{
    public const int ElementSize = 149;
    public const int BatchSize = 28;
    public static IReadOnlyList<FiestaPacket> EncodeMobs(IReadOnlyList<VisibleMob> mobs,
        ushort viewerHandle, Func<int, ushort?> resolveHandle)
    {
        ArgumentNullException.ThrowIfNull(mobs);
        ArgumentNullException.ThrowIfNull(resolveHandle);
        if (viewerHandle == 0) throw new InvalidDataException("Invalid viewer");
        var handles = new HashSet<ushort> { viewerHandle, 0, ushort.MaxValue };
        var runtimeIds = new HashSet<int>();
        var packets = new List<FiestaPacket>();
        foreach (var batch in mobs.Chunk(BatchSize))
        {
            var body = new byte[1 + batch.Length * ElementSize];
            body[0] = (byte)batch.Length;
            for (int i = 0; i < batch.Length; i++)
            {
                var mob = batch[i];
                ushort? handle = resolveHandle(mob.RuntimeId);
                if (mob.RuntimeId <= 0 || !runtimeIds.Add(mob.RuntimeId) ||
                    handle is null || !handles.Add(handle.Value) ||
                    mob.DefinitionId is < 0 or >= ushort.MaxValue ||
                    mob.Position.X < 0 || mob.Position.Y < 0)
                    throw new InvalidDataException("Invalid or colliding visible monster identity");
                var item = body.AsSpan(1 + i * ElementSize, ElementSize);
                BinaryPrimitives.WriteUInt16LittleEndian(item, handle.Value);
                item[2] = 2;
                BinaryPrimitives.WriteUInt16LittleEndian(item[3..], (ushort)mob.DefinitionId);
                BinaryPrimitives.WriteUInt32LittleEndian(item[5..], (uint)mob.Position.X);
                BinaryPrimitives.WriteUInt32LittleEndian(item[9..], (uint)mob.Position.Y);
                // Direction, flags and animation are provisional zero in the initial display.
                item[147] = 2; // not in a Kingdom Quest
            }
            packets.Add(new FiestaPacket(0x1C09, body));
        }
        return packets.AsReadOnly();
    }
}
