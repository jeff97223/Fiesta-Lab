using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record InitialItemCell(byte Box, ushort Slot, ushort ItemId, int Lot);

// NA2016 0x1047 envelope, independently written from the reviewed wire layout.
// The caller supplies verified, class-specific attribute bytes; missing attributes
// are an error, never a reason to transmit an empty or fabricated inventory.
public static class ZoneStarterInventoryCodec
{
    public static IReadOnlyList<InitialItemCell> Cells(CharacterStarterKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        if (!kit.IsValid()) throw new InvalidDataException("Invalid starter kit");
        var cells = new List<InitialItemCell>();
        ushort next = 0;
        foreach (var item in kit.Items)
        {
            bool weapon = item.ItemId == kit.WeaponId && item.Lot == 1;
            cells.Add(weapon ? new(8, kit.WeaponSlot, item.ItemId, item.Lot) :
                new(9, next++, item.ItemId, item.Lot));
        }
        return cells.AsReadOnly();
    }

    public static IReadOnlyList<FiestaPacket> Encode(OwnedCharacter character,
        CombatCharacterState state, Func<InitialItemCell, byte[]?> attributes)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(attributes);
        var kit = character.StarterKit;
        if (kit is null || character.Appearance is null || !character.Appearance.IsValid() ||
            kit.Class != character.Appearance.Class || character.CharacterId != state.Route.CharacterId ||
            state.State.Progress.Experience != 0 || state.State.Progress.Items != 0)
            throw new InvalidDataException("Unsupported initial inventory projection");

        var cells = Cells(kit);
        var packets = new List<FiestaPacket>();
        foreach (byte box in new byte[] { 9, 8, 12, 15 })
        {
            var entries = cells.Where(c => c.Box == box).ToArray();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)entries.Length);
            writer.Write(box);
            writer.Write((byte)1); // clear on the first and only packet of each box
            foreach (var cell in entries)
            {
                var attr = attributes(cell);
                if (attr is null || attr.Length > 101 || cell.Slot > 1023 ||
                    (cell.Box == 8 && attr.Length != 65))
                    throw new InvalidDataException("Missing or invalid starter item attributes");
                writer.Write((byte)(4 + attr.Length));
                writer.Write((ushort)((box << 10) | cell.Slot));
                writer.Write(cell.ItemId);
                writer.Write(attr);
                if (stream.Length > 7900)
                    throw new InvalidDataException("Starter inventory exceeds single-packet limit");
            }
            packets.Add(new FiestaPacket(0x1047, stream.ToArray()));
        }
        return packets.AsReadOnly();
    }
}
