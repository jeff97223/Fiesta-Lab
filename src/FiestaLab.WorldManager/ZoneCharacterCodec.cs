using System.Buffers.Binary;
using System.Text;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// P1 entry projection: XP, SP, stones and money use authoritative state.
// This is the first two packets of the entry sequence, not a complete login burst.
public static class ZoneCharacterCodec
{
    public const int BaseSize = 105;

    public static IReadOnlyList<FiestaPacket> EncodeInitial(OwnedCharacter character,
        CombatCharacterState state, string mapName)
    {
        ArgumentNullException.ThrowIfNull(character);
        var appearance = character.Appearance;
        var kit = character.StarterKit;
        if (character.CharacterId != state.Route.CharacterId || character.CharacterId <= 0 ||
            character.Slot > 5 || appearance is null || !appearance.IsValid() ||
            kit is null || !kit.IsValid() || kit.Class != appearance.Class ||
            state.State.Progress.Experience < 0 ||
            (state.ExperienceBand is null && state.State.Progress.Experience != 0) ||
            (state.Spirit is CharacterSpirit spirit && !spirit.IsValid) ||
            state.Position.X < 0 || state.Position.Y < 0 ||
            state.State.Hp < 0 || kit.HpStones > ushort.MaxValue || kit.SpStones > ushort.MaxValue ||
            state.SoulStones is {IsValid:false})
            throw new InvalidDataException("Missing or unsupported initial character state");

        var body = new byte[BaseSize];
        BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)character.CharacterId);
        Text(body.AsSpan(4,20), character.Name);
        body[24] = character.Slot;
        body[25] = state.ExperienceBand?.Level ?? (byte)1;
        BinaryPrimitives.WriteUInt64LittleEndian(body.AsSpan(26,8), (ulong)state.State.Progress.Experience);
        // Power/guard stones absent in the initial P1 profile.
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(38,2), (ushort)(state.SoulStones?.Hp??kit.HpStones));
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(40,2), (ushort)(state.SoulStones?.Sp??kit.SpStones));
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(42,4), (uint)state.State.Hp);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(46,4), (uint)(state.Spirit?.Current ?? kit.Sp));
        // LP and fame inactive in the initial P1 profile.
        BinaryPrimitives.WriteUInt64LittleEndian(body.AsSpan(58,8), (ulong)(state.Money ?? kit.Money));
        Text(body.AsSpan(66,12), mapName);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(78,4), (uint)state.Position.X);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(82,4), (uint)state.Position.Y);
        // Direction at 86, native CHARSTATDISTSTR at 87..92.
        for(int i=0;i<5;i++)body[87+i]=state.FreeStats.At(i);
        // RedistributePoint, PK and admin flags remain provisional P1 values.
        if (character.Prison is { } prison)
        {
            if (!prison.IsValid()) throw new InvalidDataException("Invalid persisted prison status");
            // Packed native BASE_CMD: prisonmin follows the 4-byte pkcount.
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(98,2),prison.Minutes);
        }
        var shape = new byte[]
        {
            (byte)((appearance.Gender << 7) | (appearance.Class << 2) | appearance.Race),
            appearance.Hair, appearance.HairColor, appearance.Face
        };
        return Array.AsReadOnly(new[]
        {
            new FiestaPacket(0x1038, body),
            new FiestaPacket(0x1039, shape)
        });
    }

    private static void Text(Span<byte> destination, string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length >= destination.Length ||
            !value.All(char.IsAsciiLetterOrDigit))
            throw new InvalidDataException("Invalid fixed-width character field");
        Encoding.ASCII.GetBytes(value.AsSpan(), destination);
    }
}
