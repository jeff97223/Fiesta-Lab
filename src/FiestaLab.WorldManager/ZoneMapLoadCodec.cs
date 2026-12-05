using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Initial P1 compatibility projection, not the complete gameplay parameter model.
// The source reference also uses zero placeholders for unimplemented parameters.
public static class ZoneMapLoadCodec
{
    public const int ParameterSize = 232;
    public const int AckSize = 2 + ParameterSize + 8;

    public static FiestaPacket EncodeAck(OwnedCharacter character, CombatCharacterState state)
    {
        ArgumentNullException.ThrowIfNull(character);
        var kit = character.StarterKit;
        if (kit is null || !kit.IsValid() || character.Appearance is null ||
            !character.Appearance.IsValid() || kit.Class != character.Appearance.Class ||
            character.CharacterId != state.Route.CharacterId ||
            state.Route.Identity.Handle == 0 ||
            state.State.MaxHp <= 0 || state.State.Hp < 0 ||
            state.State.Hp > state.State.MaxHp ||
            state.State.Progress.Experience != 0 || state.State.Progress.Items != 0 ||
            state.Position.X < 0 || state.Position.Y < 0)
            throw new InvalidDataException("Unsupported initial map load profile");

        var body = new byte[AckSize];
        BinaryPrimitives.WriteUInt16LittleEndian(body, state.Route.Identity.Handle);
        // Parameter offsets relative to the 232-byte block: EXP bounds 0..15,
        // stat pairs 16..143, maxima 144..167, remaining parameters 168..231.
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(146,4), (uint)state.State.MaxHp);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(150,4), (uint)kit.Sp);
        // Other parameter fields remain explicitly provisional zeros in P1.
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(234,4), (uint)state.Position.X);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(238,4), (uint)state.Position.Y);
        return new FiestaPacket(0x1802, body);
    }

    // Fresh character appearance only. Mutable equipment must eventually replace the starter kit.
    public static IReadOnlyList<FiestaPacket> EncodeInitialEquipment(OwnedCharacter character,
        CombatCharacterState state)
    {
        _ = EncodeAck(character, state);
        var kit = character.StarterKit!;
        ushort handle = state.Route.Identity.Handle;
        var packets = new List<FiestaPacket>(30);
        // Original client refresh clears each equipment slot before showing the worn items.
        for (byte slot = 1; slot <= 29; slot++)
        {
            var body = new byte[3];
            BinaryPrimitives.WriteUInt16LittleEndian(body, handle);
            body[2] = slot;
            packets.Add(new FiestaPacket(0x1C04, body));
        }
        var weapon = new byte[9];
        BinaryPrimitives.WriteUInt16LittleEndian(weapon, handle);
        BinaryPrimitives.WriteUInt16LittleEndian(weapon.AsSpan(2), kit.WeaponId);
        // Initial unenhanced weapon, no active weapon title.
        weapon[5] = kit.WeaponSlot;
        BinaryPrimitives.WriteUInt16LittleEndian(weapon.AsSpan(6), ushort.MaxValue);
        // No active licence: kill level zero (documented original fallback).
        packets.Add(new FiestaPacket(0x1C05, weapon));
        return packets.AsReadOnly();
    }

    // NA2016 ChrCommon.txt, Common table: WalkSpeed=33, RunSpeed=127.
    // Initial, unmounted/unbuffed profile only. These are protocol units;
    // the movement engine must separately validate displacement and timing.
    public static FiestaPacket EncodeInitialMovementSpeed(OwnedCharacter character,
        CombatCharacterState state)
    {
        _ = EncodeAck(character, state);
        var body = new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(body, 33);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), 127);
        return new FiestaPacket(0x203E, body);
    }

    // Final parameter refresh after the client confirms its initial map load.
    // These are P1 values only; unimplemented parameters remain provisional.
    public static IReadOnlyList<FiestaPacket> EncodeInitialRefresh(OwnedCharacter character,
        CombatCharacterState state)
    {
        // Reuse the initial profile validation; never emit starter SP for progressed characters.
        _ = EncodeAck(character, state);
        uint hp = (uint)state.State.Hp;
        uint sp = (uint)character.StarterKit!.Sp;
        byte[] flags = { 0x10,0x11,0x24,0x12,0x13,0x14,0x15,0x16,0x17,0x18,0x19,0x1A,0x1B,
                         0x00,0x01,0x02,0x03,0x05,0x06,0x07,0x08,0x09,0x0A,0x0B,0x0C,0x0D };
        var parameters = new byte[1 + 5 * flags.Length];
        parameters[0] = (byte)flags.Length;
        for (int i = 0; i < flags.Length; i++)
        {
            int offset = 1 + 5 * i;
            parameters[offset] = flags[i];
            uint value = flags[i] switch { 0x10 => hp, 0x11 => sp, _ => 0u };
            BinaryPrimitives.WriteUInt32LittleEndian(parameters.AsSpan(offset + 1, 4), value);
        }
        var health = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(health, hp);
        BinaryPrimitives.WriteUInt16LittleEndian(health.AsSpan(4), 1);
        var spirit = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(spirit, sp);
        return Array.AsReadOnly(new[]
        {
            new FiestaPacket(0x1035, parameters),
            new FiestaPacket(0x240E, health),
            new FiestaPacket(0x240F, spirit),
            new FiestaPacket(0x245F, new byte[4])
        });
    }

    public static bool IsLoadComplete(FiestaPacket packet) =>
        packet.Opcode == 0x1803 && packet.Payload.IsEmpty;
}
