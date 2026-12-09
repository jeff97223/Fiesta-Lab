using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Initial P1 result projection, not a reconstruction of original swing timing.
public static class ZoneNormalAttackCodec
{
    public static FiestaPacket EncodeStop(ushort attacker)
    {
        var body = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body, attacker);
        return new FiestaPacket(0x243D, body);
    }

    public static FiestaPacket EncodeDeath(ushort attacker,ushort defender)
    {
        var death=new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(death,defender);
        BinaryPrimitives.WriteUInt16LittleEndian(death.AsSpan(2),attacker);
        return new FiestaPacket(0x244A,death);
    }
    public static IReadOnlyList<FiestaPacket> EncodeHit(ushort attacker, ushort defender,
        PlayerHitResult hit, ushort attackSpeedMs, ushort hpOrder, byte damageIndex, byte sequence)
    {
        if (attacker is < 8000 or > 9499 || defender is < 1 or > 7999 ||
            hit.AppliedDamage < 0 || hit.Health.Hp < 0 || hit.Health.Hp > hit.Health.MaxHp ||
            hit.Killed != !hit.Health.Alive || hit.ExperienceAwarded < 0 ||
            attackSpeedMs == 0 || hpOrder == 0)
            throw new InvalidDataException("Invalid normal attack result");
        var packets = new List<FiestaPacket>();
        var start = new byte[9];
        BinaryPrimitives.WriteUInt16LittleEndian(start, attacker);
        BinaryPrimitives.WriteUInt16LittleEndian(start.AsSpan(2), defender);
        BinaryPrimitives.WriteUInt16LittleEndian(start.AsSpan(5), attackSpeedMs);
        start[7] = damageIndex;
        start[8] = sequence;
        packets.Add(new FiestaPacket(0x2447, start));
        if (hit.ExperienceAwarded > 0)
        {
            var xp = new byte[6];
            BinaryPrimitives.WriteUInt32LittleEndian(xp, (uint)hit.ExperienceAwarded);
            BinaryPrimitives.WriteUInt16LittleEndian(xp.AsSpan(4), defender);
            packets.Add(new FiestaPacket(0x240B, xp));
        }
        var damage = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(damage, attacker);
        BinaryPrimitives.WriteUInt16LittleEndian(damage.AsSpan(2), defender);
        // Zone.h PROTO_NC_BAT_SWING_DAMAGE_CMD flag bit 2 is ismissed.
        if(hit.Missed) damage[4]=4;
        // Only the displayed damage is bounded by the wire field; HP remains exact.
        BinaryPrimitives.WriteUInt16LittleEndian(damage.AsSpan(6), (ushort)Math.Min(hit.AppliedDamage, ushort.MaxValue));
        BinaryPrimitives.WriteUInt32LittleEndian(damage.AsSpan(8), (uint)hit.Health.Hp);
        BinaryPrimitives.WriteUInt16LittleEndian(damage.AsSpan(12), hpOrder);
        damage[14] = damageIndex;
        damage[15] = sequence;
        packets.Add(new FiestaPacket(0x2448, damage));
        if (hit.Killed)
        {
            packets.Add(EncodeDeath(attacker,defender));
            packets.Add(EncodeStop(attacker));
        }
        return packets.AsReadOnly();
    }
}
