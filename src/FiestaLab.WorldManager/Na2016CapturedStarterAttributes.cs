using FiestaLab.Content;

namespace FiestaLab.WorldManager;

// Candidate for the plain starter inventory model: no per-instance upgrade, title,
// random option, socket or expiry exists in that model. ItemInfo supplies the class
// and equip slot. The 2016 class-5 layout is corroborated by D03 §1.3 and the
// existing sword capture; other weapon IDs are not independently wire-validated.
public static class Na2016PlainStarterAttributes
{
    public static byte[]? Resolve(CharacterStarterCatalog catalog, InitialItemCell cell)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (catalog.FindItemDefinition(cell.ItemId) is not { } item) return null;
        return ResolvePlain(cell, item.Class, item.Equip);
    }

    // General plain-item layout from the same authoritative ItemInfo data.
    public static byte[]? Resolve(InventoryItemCatalog catalog, InitialItemCell cell)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if(catalog.Find(cell.ItemId) is {ItemClass:23} ride)
            return cell.Box==9&&cell.Lot==1&&ride.ClassicRide?.Classic is not null&&
                (cell.Riding??ride.NewRidingAttributes) is {IsValid:true} state?state.Encode():null;
        if(cell.Riding is not null)return null;
        return catalog.Find(cell.ItemId) is { } item
            ? ((item.ItemClass is 4 or 6 or 7 or 8 or 38 && !PlainEquipmentLayout.CanWear(item))||
                (item.ItemClass==38&&catalog.BraceletBase(item.Id) is null)
                ? null : ResolvePlain(cell, item.ItemClass, item.EquipCode)) : null;
    }

    private static byte[]? ResolvePlain(InitialItemCell cell, int itemClass, int equip)
    {
        if (cell.Lot <= 0) return null;
        if (itemClass == 5 && cell.Lot == 1 && (cell.Box == 9 ||
            (cell.Box == 8 && equip == cell.Slot)))
        {
            var bytes = new byte[65];
            // Three empty monster-licence entries, each ushort ID + uint kill count.
            for (int i = 0; i < 3; i++)
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(
                    bytes.AsSpan(7 + 6 * i), ushort.MaxValue);
            // No monster title; empty user title and three empty gem sockets.
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(25), ushort.MaxValue);
            bytes.AsSpan(48, 9).Fill(byte.MaxValue);
            return bytes;
        }
        // Zone.c ItemAttrCls_Armor::iac_fill2buffer returns 13+3*n.
        // Zone.h ShineItemAttr_Armor/Boot share the same packed fields.
        // Native plain creation sets the low option-header bit, no options.
        if (itemClass is 6 or 7 or 8 or 38 && PlainEquipmentLayout.Supports(itemClass,equip) &&
            cell.Lot==1 && (cell.Box==9 || (cell.Box==8 && equip==cell.Slot)))
        {
            var bytes=new byte[13];
            bytes[12]=1;
            return bytes;
        }
        // Zone.c Amulet::iac_itemcreate -o / ClearItemOptionUpgrade:
        // empty upgrade header at 12 and ordinary option header at 37.
        // No expiry, binding, enhancement or random options in this model.
        if(itemClass==4&&PlainEquipmentLayout.IsAmuletSlot(equip)&&cell.Lot==1&&
            (cell.Box==9||cell.Box==8&&(cell.Slot==equip||
                PlainEquipmentLayout.IsRingSlot(equip)&&PlainEquipmentLayout.IsRingSlot(cell.Slot))))
        {
            var bytes=new byte[38];
            bytes[12]=1;bytes[37]=1;
            return bytes;
        }
        // Native ITEMCLASS_DECORATION (10): fresh SerialNumber and binding
        // are zero (Zone.c:467668–467675); fill2buffer emits two DWORDs
        // (Zone.c:466952–466961). This also covers the native starter vault.
        if (cell.Box == 9 && itemClass == 10 && cell.Lot == 1) return new byte[8];
        // Native ItemAttrCls_SkillScroll::iac_fill2buffer advances one byte
        // without assigning a value. Use a deterministic zero padding byte,
        // not an invented quantity or per-instance field.
        if (cell.Box == 9 && itemClass == 11 && cell.Lot == 1) return new byte[1];
        if(cell.Box==9)
        {
            switch(PlainMerchantItem.QuantityWidth(itemClass))
            {
                case 1 when cell.Lot<=byte.MaxValue:return new[]{(byte)cell.Lot};
                case 2 when cell.Lot<=ushort.MaxValue:
                    var word=new byte[2];System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(word,(ushort)cell.Lot);return word;
                case 4:
                    var dword=new byte[4];System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(dword,(uint)cell.Lot);return dword;
            }
        }
        return null;
    }
}
