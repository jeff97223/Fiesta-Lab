using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// NA2016 15-byte drop record, also used by ITEMONFIELD. No fabricated loot
// item ID/quantity, and no animation dependency for existing drops in sight.
public static class ZoneLootCodec
{
    public const int ElementSize = 15;

    public static byte[] EncodeRecord(ushort handle, MapLootDrop drop, ushort mobHandle, bool canLoot)
    {
        if (handle is < 10500 or > 13499 || drop.Item is not MapItemReward item || !item.IsValid ||
            drop.Position.X < 0 || drop.Position.Y < 0)
            throw new InvalidDataException("Invalid visible item drop");
        var body = new byte[ElementSize];
        BinaryPrimitives.WriteUInt16LittleEndian(body, handle);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), item.ItemId);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), (uint)drop.Position.X);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), (uint)drop.Position.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12), mobHandle);
        body[14] = canLoot ? (byte)8 : (byte)0;
        return body;
    }

    public static FiestaPacket OnField(IReadOnlyList<byte[]> records)
    {
        if (records.Count is < 1 or > 255 || records.Any(r => r.Length != ElementSize))
            throw new InvalidDataException("Invalid item sight batch");
        var body = new byte[1 + ElementSize * records.Count];
        body[0] = (byte)records.Count;
        for (int i = 0; i < records.Count; i++)
            records[i].CopyTo(body, 1 + ElementSize * i);
        return new FiestaPacket(0x1C0B, body);
    }

    public static FiestaPacket Remove(ushort handle) => ZoneInventoryCodec.Ack(0x1805, handle);

    public static FiestaPacket PickupAck(ushort code, MapItemReward? item = null, ushort missingHandle = ushort.MaxValue)
    {
        var body = new byte[10];
        BinaryPrimitives.WriteUInt16LittleEndian(body, item?.ItemId ?? ushort.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2), (uint)(item?.Lot ?? 0));
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(6), code);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(8), missingHandle);
        return new FiestaPacket(0x300A, body);
    }
}
