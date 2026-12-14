using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Zone.c 159704–159727, 24-byte soulstone shop payload.
// Ordinary unmodified capacities: charged-item rate 1000/1000.
// The actual purchase/use transaction and admission are separate.
public static class ZoneSoulStoneCodec
{
    public static FiestaPacket Menu(SoulStoneDefinition hp,SoulStoneDefinition sp)
    {
        if(!hp.IsValid || !sp.IsValid) throw new InvalidDataException("Invalid soulstone shop parameters");
        var body=new byte[24];
        void Write(int offset,SoulStoneDefinition d)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(offset),(uint)d.Recovery);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(offset+4),(uint)d.Capacity);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(offset+8),(uint)d.UnitPrice);
        }
        Write(0,hp);
        Write(12,sp);
        return new FiestaPacket(0x3C05,body);
    }

    // Native lock completion writes absolute total (Zone.c 243067–243084).
    public static FiestaPacket PurchaseSuccess(bool hp,ushort total) =>
        ZoneInventoryCodec.Ack(hp?(ushort)0x5003:(ushort)0x5004,total);

    public static FiestaPacket PurchaseFailure(ushort error) =>
        ZoneInventoryCodec.Ack(0x5005,error);

    public static bool TryReadPurchase(FiestaPacket packet,out bool hp,out ushort count)
    {
        hp=packet.Opcode==0x5001;count=0;
        if(packet.Opcode is not (0x5001 or 0x5002) || packet.Payload.Length!=2) return false;
        count=BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span);
        return true;
    }

    public static FiestaPacket UseFailure()=>new(0x5006,Array.Empty<byte>());
    public static FiestaPacket UseSuccess(bool hp)=>new(hp?(ushort)0x5008:(ushort)0x500A,Array.Empty<byte>());
    public static FiestaPacket SomeoneUse(bool hp,ushort handle)=>
        ZoneInventoryCodec.Ack(hp?(ushort)0x500B:(ushort)0x500C,handle);

    public static bool TryReadUse(FiestaPacket packet,out bool hp)
    {
        hp=packet.Opcode==0x5007;
        return packet.Opcode is 0x5007 or 0x5009 && packet.Payload.IsEmpty;
    }
}
