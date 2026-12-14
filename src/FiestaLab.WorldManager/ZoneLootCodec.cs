using System.Buffers.Binary;
using System.Text;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// NA2016 15-byte drop record, also used by ITEMONFIELD. No fabricated loot
// item ID/quantity, and no animation dependency for existing drops in sight.
public static class ZoneLootCodec
{
    public const int ElementSize = 15;

    // PROTO_NC_ITEM_DROP_REQ, packed 14 bytes: ITEM_INVEN + u32 lot + XY.
    public static bool TryReadDrop(FiestaPacket packet,out ZoneItemAddress slot,out uint lot,out uint x,out uint y)
    {
        slot=default;lot=x=y=0;
        if(packet.Opcode!=0x3007||packet.Payload.Length!=14)return false;
        var body=packet.Payload.Span;
        slot=ZoneItemAddress.Decode(BinaryPrimitives.ReadUInt16LittleEndian(body));
        lot=BinaryPrimitives.ReadUInt32LittleEndian(body[2..]);
        x=BinaryPrimitives.ReadUInt32LittleEndian(body[6..]);
        y=BinaryPrimitives.ReadUInt32LittleEndian(body[10..]);
        return true;
    }

    public static FiestaPacket DropAck(ushort code)=>ZoneInventoryCodec.Ack(0x3008,code);

    // Native server menu: title[128], type, handle, XY, range, count,
    // two 33-byte buttons. itembreakmenu uses type 0, handle FFFF, range 1000.
    public static FiestaPacket DropMenu(PursuitPoint position)
    {
        var body=new byte[142+66];
        Encoding.ASCII.GetBytes("Do you want to drop this item?").CopyTo(body,0);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(129),ushort.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(131),checked((uint)position.X));
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(135),checked((uint)position.Y));
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(139),1000);
        body[141]=2;
        Encoding.ASCII.GetBytes("Yes").CopyTo(body,143);
        body[175]=1;
        Encoding.ASCII.GetBytes("No").CopyTo(body,176);
        return new FiestaPacket(0x3C01,body);
    }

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
