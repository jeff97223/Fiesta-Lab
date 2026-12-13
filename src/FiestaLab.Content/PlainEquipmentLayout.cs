namespace FiestaLab.Content;

// Zone.h ItemClassEnum/ItemEquipEnum, native PROTO_EQUIPMENT order.
// P1 plain weapons, ordinary head/body/leg armour and boots only.
// Shields need a separate hand-compatibility and block policy; accessories,
// enhanced/random/timed/bind-on-equip attributes are not modelled here.
public static class PlainEquipmentLayout
{
    public static bool IsWeaponSlot(int slot)=>slot is 10 or 12;
    public static bool IsArmourSlot(int slot)=>slot is 1 or 7 or 19 or 21;
    public static bool IsSlot(int slot)=>IsWeaponSlot(slot)||IsArmourSlot(slot);
    public static bool Supports(int itemClass,int slot)=>itemClass switch
    {
        5=>IsWeaponSlot(slot),
        6=>IsArmourSlot(slot),
        8=>slot==21,
        _=>false
    };
    public static bool CanWear(InventoryItemDefinition item)=>Supports(item.ItemClass,item.EquipCode)
        && (item.ItemClass==5 || item.BelongType is not (8 or 9));
    public static int AttributeLength(int slot)=>IsWeaponSlot(slot)?65:IsArmourSlot(slot)?13:0;
    public static int AvatarIndex(int slot)=>slot switch
    {1=>0,12=>2,7=>3,10=>4,19=>5,21=>6,_=>-1};
}
