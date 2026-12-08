using FiestaLab.Core;

namespace FiestaLab.Content;

// Persistent item identity by occupied cell, independent of packet attribute layouts.
// Box/slot values follow the existing starter projection. Lots are not synthetic loot tokens.
public sealed record CharacterItemCell(byte Box, ushort Slot, ushort ItemId, int Lot);

public sealed record CharacterInventory(IReadOnlyList<CharacterItemCell> Cells)
{
    internal void Validate()
    {
        if (Cells is null || Cells.Any(c => c is null || c.Box is not (8 or 9) ||
            c.Slot > 1023 || c.ItemId == ushort.MaxValue || c.Lot <= 0 ||
            (c.Box == 8 && c.Lot != 1)) ||
            Cells.Select(c => (c.Box, c.Slot)).Distinct().Count() != Cells.Count)
            throw new InvalidDataException("Invalid persistent inventory");
    }

    internal CharacterInventory Copy()
    {
        Validate();
        return new(Array.AsReadOnly(Cells.ToArray()));
    }

    public static CharacterInventory FromStarter(CharacterStarterKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        if (!kit.IsValid()) throw new InvalidDataException("Invalid starter kit");
        ushort next = 0;
        var cells = kit.Items.Select(item =>
            item.ItemId == kit.WeaponId && item.Lot == 1
                ? new CharacterItemCell(8, kit.WeaponSlot, item.ItemId, item.Lot)
                : new CharacterItemCell(9, next++, item.ItemId, item.Lot)).ToArray();
        return new CharacterInventory(cells).Copy();
    }

    // First domain operation: move a whole stack to an empty bag cell.
    // No implicit merge, grant, deletion, or equipment policy.
    internal CharacterInventory? MoveBagStack(ushort source, ushort destination)
    {
        if (source == destination || destination > 1023) return null;
        var item = Cells.SingleOrDefault(c => c.Box == 9 && c.Slot == source);
        if (item is null || Cells.Any(c => c.Box == 9 && c.Slot == destination)) return null;
        return new CharacterInventory(Cells.Select(c => c == item
            ? c with { Slot = destination } : c).ToArray()).Copy();
    }
}
