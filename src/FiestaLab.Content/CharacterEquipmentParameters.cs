namespace FiestaLab.Content;

// The original CHAR_PARAMETER_DATA stores class (PureCharParam) and Total
// cluster entries, not final engagement damage / armour / hit probabilities.
// For supported plain equipment, the derived base slots are zero; the item
// contributions populate Total. Do not add STR/CON/DEX a second time here.
// Other layers (enhancement, passive, abnormal states, free-stat tables,
// ItemPowerRate) are outside this first plain-equipment projection.
public readonly record struct CharacterEquipmentParameters(
    int WcMin, int WcMax, int Ac, int Aim, int Evasion,
    int MaMin, int MaMax, int Mr, int MagicAim, int MagicEvasion)
{
    public static CharacterEquipmentParameters FromInventory(CharacterInventory inventory, InventoryItemCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(catalog);
        var equipped = inventory.Cells.Where(c => c.Box == 8).Select(c =>
            catalog.Find(c.ItemId) ?? throw new InvalidDataException("Missing equipped item definition")).ToArray();
        // Keep the same plain weapon selection as the authoritative P1 combat host.
        var weapon = equipped.FirstOrDefault(i => i.ItemClass == 5);
        int wcMin = Math.Max(0, weapon?.MinPhysical ?? 0);
        int maMin = Math.Max(0, weapon?.MinMagic ?? 0);
        return new(wcMin, Math.Max(wcMin, weapon?.MaxPhysical ?? wcMin),
            equipped.Sum(i => Math.Max(0, i.PhysicalArmour ?? 0)),
            equipped.Sum(i => Math.Max(0, i.Aim ?? 0)),
            equipped.Sum(i => Math.Max(0, i.Evasion ?? 0)),
            maMin, Math.Max(maMin, weapon?.MaxMagic ?? maMin),
            equipped.Sum(i => Math.Max(0, i.MagicArmour ?? 0)),
            equipped.Sum(i => Math.Max(0, i.MagicAim ?? 0)),
            equipped.Sum(i => Math.Max(0, i.MagicEvasion ?? 0)));
    }
}
