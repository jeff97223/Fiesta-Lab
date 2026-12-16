using System.Buffers.Binary;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Zone.c sp_NC_ITEM_USE_REQ, so_ply_ItemUseResultPacket, smo_ply_ItemUse,
// and gds_NC_SKILL_SKILLTEACHSUC_ACK; NA2016 capture 010 corroborates responses.
public static class ZoneSkillScrollCodec
{
    public static bool TryReadUse(FiestaPacket packet,out byte slot,out byte box)
    {
        slot=box=0;
        if(packet.Opcode!=0x3015 || packet.Payload.Length!=2) return false;
        slot=packet.Payload.Span[0]; box=packet.Payload.Span[1];
        return true;
    }

    public static FiestaPacket Ack(ushort error,ushort itemId,byte box)
    {
        var body=new byte[5];
        BinaryPrimitives.WriteUInt16LittleEndian(body,error);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),itemId);
        body[4]=box;
        return new FiestaPacket(0x3016,body);
    }

    public static FiestaPacket Complete() => new(0x301A,Array.Empty<byte>());

    public static FiestaPacket Learned(ushort skillId,bool passive=false)
    {
        var body=new byte[3];
        BinaryPrimitives.WriteUInt16LittleEndian(body,skillId);
        body[2]=passive?(byte)1:(byte)0;
        return new FiestaPacket(0x4804,body);
    }
}
