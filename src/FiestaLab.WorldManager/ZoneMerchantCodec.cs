using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public static class ZoneMerchantCodec
{
    // Zone.c nrm_ShopMenuOpen / ilo_PacketMake: count, npc handle, (slot:u8,item:u16).
    // The slot resets on each tab; native client derives the tab from item data.
    public static FiestaPacket SkillShop(ushort npc,IReadOnlyList<NpcMerchantOffer> offers) =>
        TableShop(0x3C0A,npc,offers);

    public static FiestaPacket TableShop(ushort opcode,ushort npc,IReadOnlyList<NpcMerchantOffer> offers)
    {
        var known=offers.Where(o=>o.ItemId.HasValue).ToArray();
        if(opcode is not (0x3C09 or 0x3C0A or 0x3C0B) || npc is <17084 or >17339 || known.Length>1000)
            throw new InvalidDataException("Invalid merchant table menu");
        var body=new byte[4+3*known.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(body,(ushort)known.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),npc);
        for(int i=0;i<known.Length;i++)
        {
            body[4+i*3]=known[i].Position;
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(5+i*3),known[i].ItemId!.Value);
        }
        return new FiestaPacket(opcode,body);
    }

    public static bool TryReadPurchase(FiestaPacket packet,out ushort itemId,out uint lot)
    {
        itemId=0;lot=0;
        if(packet.Opcode!=0x3003 || packet.Payload.Length!=6) return false;
        itemId=BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span);
        lot=BinaryPrimitives.ReadUInt32LittleEndian(packet.Payload.Span[2..]);
        return true;
    }

    public static bool TryReadSale(FiestaPacket packet,out byte slot,out uint lot)
    {
        slot=0;lot=0;
        if(packet.Opcode!=0x3006 || packet.Payload.Length!=5) return false;
        slot=packet.Payload.Span[0];
        lot=BinaryPrimitives.ReadUInt32LittleEndian(packet.Payload.Span[1..]);
        return true;
    }

    public static FiestaPacket Balance(long money)
    {
        if(money<0) throw new ArgumentOutOfRangeException(nameof(money));
        var body=new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(body,(ulong)money);
        return new FiestaPacket(0x1033,body);
    }
}
