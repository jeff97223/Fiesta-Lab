namespace FiestaLab.Content;

// The original CHAR_PARAMETER_DATA stores class (PureCharParam) and Total
// cluster entries, not final engagement damage / armour / hit probabilities.
// For supported plain equipment, the derived base slots are zero; the item
// contributions populate Total. Do not add STR/CON/DEX a second time here.
// Includes the native bracelet level-zero flat upgrade layer. Other enhancement,
// passive, abnormal state, free-stat table and
// ItemPowerRate) are outside this first plain-equipment projection.
public readonly record struct CharacterEquipmentParameters(
    int WcMin, int WcMax, int Ac, int Aim, int Evasion,
    int MaMin, int MaMax, int Mr, int MagicAim, int MagicEvasion)
{
    public int ShieldAc { get; init; }
    public static CharacterEquipmentParameters FromInventory(CharacterInventory inventory, InventoryItemCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(catalog);
        var equipped = inventory.Cells.Where(c => c.Box == 8).Select(c =>
            catalog.Find(c.ItemId) ?? throw new InvalidDataException("Missing equipped item definition")).ToArray();
        // Zone.c so_RecalcEquipParam 165821–165828 accumulates the flat
        // MinWC/MaxWC/MinMA/MaxMA of every equipped item, not just the weapon.
        var bracelet=equipped.Where(i=>i.ItemClass==38).Select(i=>catalog.BraceletBase(i.Id)
            ??throw new InvalidDataException("Missing native bracelet level-zero profile")).ToArray();
        int wcBonus=bracelet.Sum(b=>b.Wc),maBonus=bracelet.Sum(b=>b.Ma);
        int wcMin = equipped.Sum(i=>Math.Max(0,i.MinPhysical??0))+wcBonus;
        int wcMax = equipped.Sum(i=>Math.Max(Math.Max(0,i.MinPhysical??0),i.MaxPhysical??0))+wcBonus;
        int maMin = equipped.Sum(i=>Math.Max(0,i.MinMagic??0))+maBonus;
        int maMax = equipped.Sum(i=>Math.Max(Math.Max(0,i.MinMagic??0),i.MaxMagic??0))+maBonus;
        return new CharacterEquipmentParameters(wcMin,wcMax,
            equipped.Sum(i => Math.Max(0, i.PhysicalArmour ?? 0))+bracelet.Sum(b=>b.Ac),
            equipped.Sum(i => Math.Max(0, i.Aim ?? 0)),
            equipped.Sum(i => Math.Max(0, i.Evasion ?? 0)),
            maMin,maMax,
            equipped.Sum(i => Math.Max(0, i.MagicArmour ?? 0))+bracelet.Sum(b=>b.Mr),
            equipped.Sum(i => Math.Max(0, i.MagicAim ?? 0)),
            equipped.Sum(i => Math.Max(0, i.MagicEvasion ?? 0)))
            {ShieldAc=equipped.Sum(i=>Math.Max(0,i.ShieldAc??0))+bracelet.Sum(b=>b.ShieldAc)};
    }
}
