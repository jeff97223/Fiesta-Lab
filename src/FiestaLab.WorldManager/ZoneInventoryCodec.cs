using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Server-owned profile. 48 is the base client capacity without expansion effects
// (existing C export Inventory::GetEmptySlotCount); callers may supply a different capacity.
public sealed record ZoneInventorySettings(Func<InitialItemCell, byte[]?> Attributes,
    InventoryItemCatalog? Catalog = null, int BagCapacity = 48, int PickupRange = 125);

public readonly record struct ZoneItemAddress(byte Box, ushort Slot)
{
    public ushort Packed => checked((ushort)((Box << 10) | Slot));
    public static ZoneItemAddress Decode(ushort value) => new((byte)(value >> 10), (ushort)(value & 1023));
}

// FiestaLib Item.cs and 2016 Z04/Z05 analysis: delta includes other cell of exchange,
// location and item ID, with class attributes only when the cell is occupied.
public static class ZoneInventoryCodec
{
    // Zone.h PROTO_NC_ITEM_SPLIT_REQ: two packed ITEM_INVEN addresses and u32 lot.
    public static bool TryReadSplit(FiestaPacket packet,out ZoneItemAddress from,out ZoneItemAddress to,out uint lot)
    {
        from=to=default;lot=0;
        if(packet.Opcode!=0x300D||packet.Payload.Length!=8)return false;
        var body=packet.Payload.Span;
        from=ZoneItemAddress.Decode(BinaryPrimitives.ReadUInt16LittleEndian(body));
        to=ZoneItemAddress.Decode(BinaryPrimitives.ReadUInt16LittleEndian(body[2..]));
        lot=BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
        return true;
    }

    public static FiestaPacket Ack(ushort opcode, ushort code)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, code);
        return new FiestaPacket(opcode, bytes);
    }

    public static FiestaPacket? Cell(ZoneItemAddress exchange, ZoneItemAddress location,
        CharacterItemCell? item, Func<InitialItemCell, byte[]?> attributes)
    {
        if (location.Box is not (8 or 9) || location.Slot > 1023 ||
            exchange.Box is not (8 or 9) || exchange.Slot > 1023 ||
            (location.Box == 8 && !PlainEquipmentLayout.IsSlot(location.Slot))) return null;
        byte[] attr = Array.Empty<byte>();
        if (item is not null)
        {
            if (item.Box != location.Box || item.Slot != location.Slot || item.ItemId == ushort.MaxValue ||
                item.Lot <= 0) return null;
            var bytes = attributes(new InitialItemCell(item.Box, item.Slot, item.ItemId, item.Lot){Riding=item.Riding});
            if (bytes is null || bytes.Length > 101 || (location.Box == 8 && !PlainEquipmentLayout.ValidAttributeLength(location.Slot,bytes.Length))) return null;
            attr = bytes;
        }
        int idOffset = location.Box == 8 ? 3 : 4;
        var body = new byte[idOffset + 2 + attr.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(body, exchange.Packed);
        if (location.Box == 8) body[2] = (byte)location.Slot;
        else BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), location.Packed);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(idOffset), item?.ItemId ?? ushort.MaxValue);
        attr.CopyTo(body, idOffset + 2);
        return new FiestaPacket(location.Box == 8 ? (ushort)0x3002 : (ushort)0x3001, body);
    }
}
