namespace FiestaLab.Content;

// Zone.h ItemClassEnum/ItemEquipEnum, native PROTO_EQUIPMENT order.
// P1 plain weapons, shields, ordinary head/body/leg armour and boots.
// Plain amulets (rings, necklace, earring) are private equipment cells.
// Bracelets use the native level-zero upgrade table. Enhanced/random/timed/bind-on-equip attributes are separate.
public static class PlainEquipmentLayout
{
    public static bool IsWeaponSlot(int slot)=>slot is 10 or 12;
    public static bool IsArmourSlot(int slot)=>slot is 1 or 7 or 19 or 21;
    public static bool IsRingSlot(int slot)=>slot is 15 or 16;
    public static bool IsAmuletSlot(int slot)=>slot is 6 or 23||IsRingSlot(slot);
    public static bool IsSlot(int slot)=>IsWeaponSlot(slot)||IsArmourSlot(slot)||IsAmuletSlot(slot)||slot==14;
    public static bool Supports(int itemClass,int slot)=>itemClass switch
    {
        4=>IsAmuletSlot(slot),
        5=>IsWeaponSlot(slot),
        6=>IsArmourSlot(slot),
        7=>slot==10,
        8=>slot==21,
        38=>slot==14,
        _=>false
    };
    public static bool CanWear(InventoryItemDefinition item)=>Supports(item.ItemClass,item.EquipCode)
        && (item.ItemClass==5 || item.BelongType is not (8 or 9))
        && (item.ItemClass!=7 || item.ShieldAc is >=0)
        && (item.ItemClass!=4 || item.ItemType==0);
    // Left-hand slot may contain a weapon OR a shield; item class decides
    // the brief opcode and attack eligibility, not the equipment position.
    public static bool IsShield(CharacterItemCell cell,InventoryItemCatalog? catalog)=>
        cell.Box==8&&cell.Slot==10&&catalog?.Find(cell.ItemId)?.ItemClass==7;
    public static bool IsWeapon(CharacterItemCell cell,InventoryItemCatalog? catalog)=>
        cell.Box==8&&IsWeaponSlot(cell.Slot)&&!IsShield(cell,catalog);
    public static bool ValidAttributeLength(int slot,int length)=>
        length==AttributeLength(slot)||slot==10&&length==13;
    public static int AttributeLength(int slot)=>IsWeaponSlot(slot)?65:IsArmourSlot(slot)||slot==14?13:IsAmuletSlot(slot)?38:0;
    public static int AvatarIndex(int slot)=>slot switch
    {1=>0,12=>2,7=>3,10=>4,19=>5,21=>6,_=>-1};
}
