using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public readonly record struct ZoneObjectSkillRequest(ushort SkillId, ushort TargetHandle);

// Candidate layouts: NA2016 five-byte header (FiestaLib and pinata-re),
// later nine-byte header (inspected Fiesta2 H/C exports). Keep them distinct.
// Neither is claimed verified by a live client test.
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

    public static FiestaPacket EncodeAbort(ushort caster)
    {
        var body=new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body,caster);
        return new FiestaPacket(0x2438,body);
    }

    public static FiestaPacket EncodeCastSuccess() => new FiestaPacket(0x2435, Array.Empty<byte>());

    // Error selected by the trusted server; the protocol carries a ushort, not a local Outcome enum.
    public static FiestaPacket EncodeCastFailure(ushort error)
    {
        var body = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body, error);
        return new FiestaPacket(0x2434, body);
    }

    public static FiestaPacket EncodeSpirit(uint remaining)
    {
        var body = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(body, remaining);
        return new FiestaPacket(0x240F, body);
    }

    // One target; native enchant/resist bits are projected separately from damage.
    // Domain hit already resolved. Sequence and HP order belong to the server.
    public static FiestaPacket EncodeDamage(ushort caster, ZoneObjectSkillRequest request,
        ushort sequence, ushort hpOrder, PlayerHitResult hit) =>
        EncodeDamageVariant(caster, request, sequence, hpOrder, hit, true);

    public static FiestaPacket EncodeDamageNa2016(ushort caster, ZoneObjectSkillRequest request,
        ushort sequence, ushort hpOrder, PlayerHitResult hit) =>
        EncodeDamageVariant(caster, request, sequence, hpOrder, hit, false);

    private static FiestaPacket EncodeDamageVariant(ushort caster, ZoneObjectSkillRequest request,
        ushort sequence, ushort hpOrder, PlayerHitResult hit, bool extendedHeader)
    {
        if (hit.AppliedDamage < 0 || hit.Health.MaxHp <= 0 ||
            hit.Health.Hp < 0 || hit.Health.Hp > hit.Health.MaxHp ||
            hit.Killed != !hit.Health.Alive ||
            (hit.Missed && (hit.AppliedDamage != 0 || hit.Killed)))
            throw new InvalidDataException("Invalid skill result");
        int offset = extendedHeader ? 9 : 5;
        var body = new byte[offset + 14];
        BinaryPrimitives.WriteUInt16LittleEndian(body, sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), caster);
        body[4] = 1;
        if (extendedHeader)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(5), request.SkillId);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(7), request.TargetHandle);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(offset), request.TargetHandle);
        body[offset + 2] = (byte)((hit.Missed ? 4 : 1) | (hit.SkillStatus switch
        {
            SkillStatusOutcome.None=>0,
            SkillStatusOutcome.Applied=>0x20,
            SkillStatusOutcome.Resisted=>0x40,
            (SkillStatusOutcome.Applied|SkillStatusOutcome.Resisted)=>0x60,
            _=>throw new InvalidDataException("Unknown skill effect result")
        }));
        body[offset + 3] = hit.Killed ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(offset + 4), (uint)hit.AppliedDamage);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(offset + 8), (uint)hit.Health.Hp);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(offset + 12), hpOrder);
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
