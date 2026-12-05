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

    public static bool IsLoadComplete(FiestaPacket packet) =>
        packet.Opcode == 0x1803 && packet.Payload.IsEmpty;
}
