using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record InitialItemCell(byte Box, ushort Slot, ushort ItemId, int Lot)
{
    public RidingItemAttributes? Riding {get;init;}
}

// NA2016 0x1047 envelope, independently written from the reviewed wire layout.
// The live session projects the authoritative inventory, not the creation kit.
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
        CombatCharacterState state, CharacterInventory inventory, Func<InitialItemCell, byte[]?> attributes)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(inventory);
        var kit = character.StarterKit;
        if (kit is null || character.Appearance is null || !character.Appearance.IsValid() ||
            kit.Class != character.Appearance.Class || character.CharacterId != state.Route.CharacterId)
            throw new InvalidDataException("Unsupported initial inventory projection");

        // Legacy tokens are not physical item cells. Never recreate the starter kit here.
        if (inventory.Cells is null || inventory.Cells.Any(c => c is null || c.Box is not (8 or 9) ||
            c.Slot > 1023 || c.ItemId == ushort.MaxValue || c.Lot <= 0 || (c.Box == 8 && c.Lot != 1)) ||
            inventory.Cells.Select(c => (c.Box, c.Slot)).Distinct().Count() != inventory.Cells.Count)
            throw new InvalidDataException("Invalid authoritative inventory cells");
        var cells = inventory.Cells.Select(c => new InitialItemCell(c.Box, c.Slot, c.ItemId, c.Lot){Riding=c.Riding}).ToArray();
        var packets = new List<FiestaPacket>();
        foreach (byte box in new byte[] { 9, 8, 12, 15 })
        {
            var entries = cells.Where(c => c.Box == box).OrderBy(c => c.Slot).ToArray();
            if (entries.Length > byte.MaxValue)
                throw new InvalidDataException("Inventory exceeds single-packet entry count");
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)entries.Length);
            writer.Write(box);
            writer.Write((byte)1); // clear on the first and only packet of each box
            foreach (var cell in entries)
            {
                var attr = attributes(cell);
                if (attr is null || attr.Length > 101 || cell.Slot > 1023 ||
                    (cell.Box == 8 && (!PlainEquipmentLayout.IsSlot(cell.Slot) ||
                        !PlainEquipmentLayout.ValidAttributeLength(cell.Slot,attr.Length))))
                    throw new InvalidDataException("Missing or invalid item attributes");
                writer.Write((byte)(4 + attr.Length));
                writer.Write((ushort)((box << 10) | cell.Slot));
                writer.Write(cell.ItemId);
                writer.Write(attr);
                if (stream.Length > 7900)
                    throw new InvalidDataException("Inventory exceeds single-packet limit");
            }
            packets.Add(new FiestaPacket(0x1047, stream.ToArray()));
        }
        return packets.AsReadOnly();
    }
}
