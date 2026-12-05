using System.Buffers.Binary;
using System.Text;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Presentation data must come from the trusted character/profile store.
// P1 does not implement KQ, deletion scheduling or paid renaming.
public sealed record AvatarPresentation
{
    public required ushort Level { get; init; }
    public required string LoginMap { get; init; }
    public required byte Gender { get; init; }
    public required byte Class { get; init; }
    public required byte Race { get; init; }
    public required byte Hair { get; init; }
    public required byte HairColor { get; init; }
    public required byte Face { get; init; }
    public required IReadOnlyList<ushort> Equipment { get; init; }
    public required byte LeftUpgrade { get; init; }
    public required byte RightUpgrade { get; init; }
    public required byte BodyUpgrade { get; init; }
    public required byte LegUpgrade { get; init; }
    public required byte ShoesUpgrade { get; init; }
    public required uint TutorialState { get; init; }
    public required byte TutorialStep { get; init; }
}

public static class CharacterListCodec
{
    public const int AvatarSize = 130;

    // Candidate NA2016 format cross-checked against Pinata user.ex/packet.ex,
    // avatar.ex and FiestaLib SharedTypes.cs/User.cs. No network send here.
    public static FiestaPacket Encode(ushort handle, IReadOnlyList<OwnedCharacter> characters,
        Func<OwnedCharacter, AvatarPresentation?> resolve)
    {
        ArgumentNullException.ThrowIfNull(characters);
        ArgumentNullException.ThrowIfNull(resolve);
        if (handle == 0 || characters.Count > 6)
            throw new ArgumentException("Invalid world session or character count.");
        var payload = new byte[3 + AvatarSize * characters.Count];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, handle);
        payload[2] = (byte)characters.Count;
        var slots = new HashSet<byte>();
        var ids = new HashSet<int>();
        for (int i = 0; i < characters.Count; i++)
        {
            var c = characters[i];
            if (c is null || c.CharacterId <= 0 || c.AccountId <= 0 || c.Slot > 5 ||
                !slots.Add(c.Slot) || !ids.Add(c.CharacterId) ||
                c.AccountId != characters[0].AccountId || c.WorldNumber != characters[0].WorldNumber)
                throw new InvalidDataException("Invalid or mixed character roster.");
            var p = resolve(c) ?? throw new InvalidDataException("Missing character presentation.");
            EncodeAvatar(payload.AsSpan(3 + AvatarSize * i, AvatarSize), c, p);
        }
        return new FiestaPacket(0x0C14, payload);
    }

    public static FiestaPacket EncodeCreated(OwnedCharacter character, AvatarPresentation presentation)
    {
        var list = Encode(1, new[] { character }, _ => presentation);
        var body = list.Payload.Span[2..].ToArray();
        body[1+120] = 0; // creation ACK differs from character list marker
        return new FiestaPacket(0x1406,body);
    }

    private static void EncodeAvatar(Span<byte> b, OwnedCharacter c, AvatarPresentation p)
    {
        if (p.Level == 0 || p.Gender > 1 || p.Class > 31 || p.Race > 3 ||
            p.Equipment is null || p.Equipment.Count != 20 ||
            p.LeftUpgrade > 15 || p.RightUpgrade > 15 || p.BodyUpgrade > 15 ||
            p.LegUpgrade > 15 || p.ShoesUpgrade > 15)
            throw new InvalidDataException("Invalid character presentation.");
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)c.CharacterId);
        Text(b.Slice(4, 20), c.Name);
        BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(24, 2), p.Level);
        b[26] = c.Slot;
        Text(b.Slice(27, 12), p.LoginMap);
        // 39..43: no scheduled deletion.
        b[44] = (byte)((p.Gender << 7) | (p.Class << 2) | p.Race);
        b[45] = p.Hair;
        b[46] = p.HairColor;
        b[47] = p.Face;
        for (int i = 0; i < 20; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(48 + 2 * i, 2), p.Equipment[i]);
        b[88] = (byte)((p.RightUpgrade << 4) | p.LeftUpgrade);
        b[89] = (byte)((p.LegUpgrade << 4) | p.BodyUpgrade);
        b[90] = (byte)(0xF0 | p.ShoesUpgrade);
        BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(91, 4), uint.MaxValue);
        // 95..118: inactive KQ state, provisional zero map/coordinates/date in P1.
        // 119..124: no pending ID change; initial marker per character-list reference.
        b[120] = 0x64;
        BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(125, 4), p.TutorialState);
        b[129] = p.TutorialStep;
    }

    private static void Text(Span<byte> destination, string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length >= destination.Length ||
            value.Any(c => c < 0x21 || c > 0x7e))
            throw new InvalidDataException("Invalid fixed-width character field.");
        Encoding.ASCII.GetBytes(value.AsSpan(), destination);
    }
}
