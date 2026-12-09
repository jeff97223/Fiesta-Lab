using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public readonly record struct ZoneObjectSkillRequest(ushort SkillId, ushort TargetHandle);

// Candidate wire layout from the inspected Fiesta2 H/C exports.
// The 9-byte damage header differs from the pinned FiestaLib generated 5-byte stub.
// Not wired to the live dispatcher until the target-client variant and cast ACK are verified.
public static class ZoneMagicSkillCodec
{
    public static bool TryReadRequest(FiestaPacket packet, out ZoneObjectSkillRequest request)
    {
        request = default;
        if (packet.Opcode != 0x2440 || packet.Payload.Length != 4) return false;
        var body = packet.Payload.Span;
        request = new(BinaryPrimitives.ReadUInt16LittleEndian(body),
            BinaryPrimitives.ReadUInt16LittleEndian(body[2..]));
        return true;
    }

    public static FiestaPacket EncodeStart(ZoneObjectSkillRequest request, ushort sequence)
    {
        var body = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(body, request.SkillId);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), request.TargetHandle);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4), sequence);
        return new FiestaPacket(0x244E, body);
    }

    public static FiestaPacket EncodeSpirit(uint remaining)
    {
        var body = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(body, remaining);
        return new FiestaPacket(0x240F, body);
    }

    // One target, no critical, shield, heal, enchant, resist or equipment effects.
    // Domain hit already resolved. Sequence and HP order belong to the server.
    public static FiestaPacket EncodeDamage(ushort caster, ZoneObjectSkillRequest request,
        ushort sequence, ushort hpOrder, PlayerHitResult hit)
    {
        if (hit.AppliedDamage < 0 || hit.Health.MaxHp <= 0 ||
            hit.Health.Hp < 0 || hit.Health.Hp > hit.Health.MaxHp ||
            hit.Killed != !hit.Health.Alive || hpOrder == 0 ||
            (hit.Missed && (hit.AppliedDamage != 0 || hit.Killed)))
            throw new InvalidDataException("Invalid skill result");
        var body = new byte[23];
        BinaryPrimitives.WriteUInt16LittleEndian(body, sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), caster);
        body[4] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(5), request.SkillId);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(7), request.TargetHandle);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(9), request.TargetHandle);
        body[11] = hit.Missed ? (byte)4 : (byte)1;
        body[12] = hit.Killed ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(13), (uint)hit.AppliedDamage);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(17), (uint)hit.Health.Hp);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(21), hpOrder);
        return new FiestaPacket(0x2452, body);
    }

    public static FiestaPacket EncodeBlast(ushort caster, ushort skillId, ushort sequence)
    {
        var body = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(body, sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), caster);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4), skillId);
        return new FiestaPacket(0x2457, body);
    }
}
