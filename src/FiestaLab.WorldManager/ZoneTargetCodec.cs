using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// NA2016 target request and initial target info; monster-only P1 profile.
public static class ZoneTargetCodec
{
    public static bool TryReadRequest(FiestaPacket packet, out ushort handle)
    {
        handle = ushort.MaxValue;
        if (packet.Opcode != 0x2401 || packet.Payload.Length != 2) return false;
        handle = BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span);
        return true;
    }

    public static FiestaPacket EncodeClear()
    {
        var body = new byte[30];
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1), ushort.MaxValue);
        return new FiestaPacket(0x2402, body);
    }

    public static FiestaPacket EncodeMob(ushort handle, VisibleMob mob, ushort hpOrder)
    {
        if (handle is < 1 or > 7999 || mob.RuntimeId <= 0 ||
            !mob.Health.Alive || mob.Health.Hp > mob.Health.MaxHp ||
            mob.Level is < 1 or > 255 || hpOrder == 0)
            throw new InvalidDataException("Invalid monster target snapshot");
        var body = new byte[30];
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1), handle);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(3), (uint)mob.Health.Hp);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7), (uint)mob.Health.MaxHp);
        // SP and LP absent from our initial monster combat model: provisional zero.
        body[27] = (byte)mob.Level;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(28), hpOrder);
        return new FiestaPacket(0x2402, body);
    }
}
