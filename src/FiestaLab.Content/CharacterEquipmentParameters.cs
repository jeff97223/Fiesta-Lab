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
    public NativeGradeBonus Grade { get; init; }
    public int GradeHp=>checked(5*Grade.Con+Grade.Hp);
    public int GradeSp=>checked(5*Grade.Men+Grade.Sp);
    public CharacterClassStats EffectiveClass(CharacterClassStats natural)=>natural with
    {
        Strength=Math.Max(1,checked(natural.Strength+Grade.Str)),
        Constitution=Math.Max(1,checked(natural.Constitution+Grade.Con)),
        Dexterity=Math.Max(1,checked(natural.Dexterity+Grade.Dex)),
        Intelligence=Math.Max(1,checked(natural.Intelligence+Grade.Int)),
        MentalPower=Math.Max(1,checked(natural.MentalPower+Grade.Men))
    };
    public int TotalAim=>checked((int)((long)Aim*(1000+Grade.HitRateDelta)/1000));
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
        var grade=equipped.Aggregate(default(NativeGradeBonus),(sum,item)=>sum.Add(catalog.GradeBonus(item.Id)));
        int wcBonus=checked(bracelet.Sum(b=>b.Wc)+grade.Wc),maBonus=checked(bracelet.Sum(b=>b.Ma)+grade.Ma);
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
            {ShieldAc=equipped.Sum(i=>Math.Max(0,i.ShieldAc??0))+bracelet.Sum(b=>b.ShieldAc),Grade=grade};
    }
}
