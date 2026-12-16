using FiestaLab.Core;

namespace FiestaLab.Content;

// Persistent item identity by occupied cell, independent of packet attribute layouts.
// Box/slot values follow the existing starter projection. Lots are not synthetic loot tokens.
public sealed record CharacterItemCell(byte Box, ushort Slot, ushort ItemId, int Lot)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RidingItemAttributes? Riding {get;init;}
}
public sealed record EquipmentDisplacement(CharacterItemCell Worn,CharacterItemCell Bag);

// Only item attributes that the current persistent plain model and Zone codecs
// actually represent. Special currencies/charged items are not inferred.
public static class PlainMerchantItem
{
    public static int QuantityWidth(int itemClass)=>itemClass switch
    {
        // Fiesta2.bin.c 501280–501710 reads these pure lot attributes.
        0 or 12 or 14 or 19 or 20 or 22 or 25 or 33 or 34=>1,
        1 or 3 or 21 or 35=>2,
        2 or 24=>4,
        _=>0
    };
    public static bool IsQuantity(InventoryItemDefinition item)=>QuantityWidth(item.ItemClass) switch
    {
        1=>item.MaxLot is >0 and <=byte.MaxValue,
        2=>item.MaxLot is >0 and <=ushort.MaxValue,
        4=>item.MaxLot is >0,
        _=>false
    };
    public static bool IsStack(InventoryItemDefinition item)=>item.MaxLot>1&&IsQuantity(item);
    public static bool IsSingle(InventoryItemDefinition item) =>
        IsQuantity(item)&&item.MaxLot==1 ||
        item.ItemClass==11 && item.ItemType==1 && item.MaxLot==1 ||
        PlainEquipmentLayout.CanWear(item)||item.ClassicRide?.Classic is not null&&item.MaxLot==1;
    public static bool CanBuy(InventoryItemDefinition item,uint lot) =>
        item.BuyPrice is >0 && item.BuyDemandLevel is >=0 && lot>0 &&
        (IsStack(item) || IsSingle(item) && lot==1);
    public static bool CanSell(InventoryItemDefinition item,int lot) =>
        lot>0 && (IsStack(item) && lot<=item.MaxLot.GetValueOrDefault() ||
            IsSingle(item) && lot==1);
}

public sealed record CharacterInventory(IReadOnlyList<CharacterItemCell> Cells)
{
    internal void Validate()
    {
        if (Cells is null || Cells.Any(c => c is null || c.Box is not (8 or 9) ||
            c.Slot > 1023 || c.ItemId == ushort.MaxValue || c.Lot <= 0 ||
            (c.Box == 8 && c.Lot != 1)||c.Riding is {} ride&&(c.Box!=9||c.Lot!=1||!ride.IsValid)) ||
            Cells.Count(c=>c.Riding?.DuringRide==true)>1 ||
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

    // One immutable plan shared by wire preflight and durable world mutation.
    // Native automatic conflict removal needs free bag cells BEFORE equipping;
    // the incoming cell is occupied and reserved, not available to the iterator.
    public CharacterInventory? PlanEquip(ushort source,InventoryItemCatalog catalog,int classId,int level,
        int capacity,out ushort destination,out IReadOnlyList<EquipmentDisplacement> displaced,ushort? requestedRing=null)
    {
        destination=0;displaced=Array.Empty<EquipmentDisplacement>();
        if(capacity is <1 or >1024||source>=capacity)return null;
        var item=Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==source);
        if(item is null||item.Lot!=1||catalog.Find(item.ItemId) is not {} def||
            !PlainEquipmentLayout.CanWear(def)||!catalog.CanEquip(item.ItemId,classId,level))return null;
        var rules=catalog.EquipmentRules;
        if(def.ItemClass is 4 or 7 or 38&&rules is null)return null;
        if(def.ItemClass==38&&catalog.BraceletBase(def.Id) is null)return null;
        ushort slot=(ushort)def.EquipCode;
        if(requestedRing.HasValue&&(def.ItemClass!=4||!PlainEquipmentLayout.IsRingSlot(slot)||
            !PlainEquipmentLayout.IsRingSlot(requestedRing.Value)))return null;
        if(rules is not null)
        {
            if(rules.SelectSlot(item.ItemId,this) is not ushort selected)return null;
            // Rings share ISET profile 18. Ordinary equip chooses the first
            // free permitted position, explicit 3010 chooses the named ring.
            if(def.ItemClass==4&&PlainEquipmentLayout.IsRingSlot(slot))
            {
                if(rules.Profile(item.ItemId) is not int profile||
                    !PlainEquipmentLayout.IsRingSlot(selected))return null;
                slot=requestedRing??selected;
                if(rules.Flag(profile,slot)!=1)return null;
            }
            else if(selected!=slot)return null;
        }
        var conflicts=new List<EquipmentDisplacement>();
        var occupied=Cells.Where(c=>c.Box==9).Select(c=>(int)c.Slot).ToHashSet();
        foreach(var worn in Cells.Where(c=>c.Box==8&&c.Slot!=slot).OrderBy(c=>c.Slot))
        {
            if(rules is null)
            {
                // Older isolated fixture data has no server equip matrix.
                if(PlainEquipmentLayout.IsWeaponSlot(slot)&&PlainEquipmentLayout.IsWeaponSlot(worn.Slot))return null;
                continue;
            }
            if(rules.Conflicts(item.ItemId,slot,worn) is not bool conflict)return null;
            if(!conflict)
            {
                // Dual wield itself is not in this plain slice. Native
                // sword+shield is valid; two weapons remain unsupported.
                if(def.ItemClass==5&&PlainEquipmentLayout.IsWeapon(worn,catalog))return null;
                continue;
            }
            if(!PlainEquipmentLayout.IsSlot(worn.Slot))return null;
            int free=Enumerable.Range(0,capacity).FirstOrDefault(i=>!occupied.Contains(i),-1);
            if(free<0)return null;
            occupied.Add(free);
            conflicts.Add(new(worn,worn with {Box=9,Slot=(ushort)free}));
        }
        var old=Cells.SingleOrDefault(c=>c.Box==8&&c.Slot==slot);
        var moved=conflicts.ToDictionary(c=>c.Worn,c=>c.Bag);
        var next=new CharacterInventory(Cells.Select(c=>c==item?c with {Box=8,Slot=slot}:
            c==old?c with {Box=9,Slot=source}:moved.GetValueOrDefault(c,c)).ToArray()).Copy();
        destination=slot;displaced=conflicts.AsReadOnly();
        return next;
    }

    internal CharacterInventory? EquipWeapon(ushort source,InventoryItemCatalog catalog,int classId,int level,int capacity=48,ushort? requestedRing=null)
        =>PlanEquip(source,catalog,classId,level,capacity,out _,out _,requestedRing);

    internal CharacterInventory? UnequipWeapon(ushort source, ushort destination)
    {
        if (!PlainEquipmentLayout.IsSlot(source) || destination > 1023 ||
            Cells.Any(c => c.Box == 9 && c.Slot == destination)) return null;
        var item = Cells.SingleOrDefault(c => c.Box == 8 && c.Slot == source);
        if (item is null) return null;
        return new CharacterInventory(Cells.Select(c => c == item
            ? c with { Box = 9, Slot = destination } : c).ToArray()).Copy();
    }

    internal CharacterInventory? ConsumeBagItem(ushort slot,ushort expectedItemId)
    {
        var item=Cells.SingleOrDefault(c=>c.Box==9 && c.Slot==slot && c.ItemId==expectedItemId);
        if(item is null || item.Lot<=0) return null;
        return new CharacterInventory(item.Lot==1 ? Cells.Where(c=>c!=item).ToArray() :
            Cells.Select(c=>c==item ? c with {Lot=c.Lot-1} : c).ToArray()).Copy();
    }

    internal CharacterInventory? ConsumeBagLot(ushort slot,ushort expectedItemId,int quantity)
    {
        var item=Cells.SingleOrDefault(c=>c.Box==9 && c.Slot==slot && c.ItemId==expectedItemId);
        if(item is null || quantity<=0 || quantity>item.Lot) return null;
        return new CharacterInventory(item.Lot==quantity ? Cells.Where(c=>c!=item).ToArray() :
            Cells.Select(c=>c==item ? c with {Lot=c.Lot-quantity} : c).ToArray()).Copy();
    }

    // Zone.c 236891–236963: cap a stack purchase to MaxLot, search the
    // first identical unlocked stack that fits the whole amount, else empty cell.
    // The local plain model has no individual attributes for byte-lot items.
    public Outcome PlanMerchantPurchase(InventoryItemDefinition item,uint requestedLot,int capacity,
        out CharacterInventory? next,out CharacterItemCell? acquired,out long cost)
    {
        next=null;acquired=null;cost=0;
        if(capacity is <1 or >1024 || !PlainMerchantItem.CanBuy(item,requestedLot)) return Outcome.Invalid;
        bool stack=PlainMerchantItem.IsStack(item);
        int quantity=stack?(int)Math.Min(requestedLot,(uint)item.MaxLot.GetValueOrDefault()):1;
        if(item.BuyPrice.GetValueOrDefault()>long.MaxValue/quantity) return Outcome.Invalid;
        cost=item.BuyPrice.GetValueOrDefault()*quantity;
        if(stack)
        {
            var existing=Cells.Where(c=>c.Box==9 && c.Slot<capacity && c.ItemId==item.Id &&
                    c.Lot>0 && c.Lot<=item.MaxLot.GetValueOrDefault()-quantity)
                .OrderBy(c=>c.Slot).FirstOrDefault();
            if(existing is not null)
            {
                var merged=existing with {Lot=existing.Lot+quantity};
                next=new CharacterInventory(Cells.Select(c=>c==existing?merged:c).ToArray()).Copy();
                acquired=merged;
                return Outcome.Ok;
            }
        }
        next=AddDrop(new MapItemReward(item.Id,quantity),capacity,item.NewRidingAttributes);
        if(next is null) return Outcome.Full;
        acquired=next.Cells.Single(c=>!Cells.Any(old=>old.Box==c.Box && old.Slot==c.Slot));
        return Outcome.Ok;
    }

    // Zone.c so_ply_PickupItem 244787–244846: try the first identical
    // stack that fits the entire ground lot, otherwise take one free cell.
    // Only the already-supported plain byte-lot classes are merged here.
    // Keep this plan shared by wire preflight and authoritative persistence.
    public Outcome PlanLootPickup(MapItemReward item, InventoryItemDefinition definition, int capacity,
        out CharacterInventory? next, out CharacterItemCell? acquired)
    {
        next=null; acquired=null;
        if(!item.IsValid || item.ItemId!=definition.Id || capacity is <1 or >1024)
            return Outcome.Invalid;
        RidingItemAttributes? riding=definition.NewRidingAttributes;
        if(item.Attributes is not null)
        {
            if(riding is null||item.Attributes is not RidingItemAttributes instance||!instance.CanBeGroundItem)
                return Outcome.Invalid;
            riding=instance;
        }
        if(PlainMerchantItem.IsQuantity(definition))
        {
            if(item.Lot>definition.MaxLot.GetValueOrDefault())
                return Outcome.Invalid;
            int maximum=definition.MaxLot.GetValueOrDefault();
            var existing=Cells.Where(c=>PlainMerchantItem.IsStack(definition)&&c.Box==9 && c.Slot<capacity && c.ItemId==item.ItemId &&
                c.Lot>0 && c.Lot<=maximum-item.Lot).OrderBy(c=>c.Slot).FirstOrDefault();
            if(existing is not null)
            {
                var merged=existing with {Lot=existing.Lot+item.Lot};
                next=new CharacterInventory(Cells.Select(c=>c==existing?merged:c).ToArray()).Copy();
                acquired=merged;
                return Outcome.Ok;
            }
        }
        if(definition.ClassicRide?.Classic is not null&&item.Lot!=1)return Outcome.Invalid;
        next=AddDrop(item,capacity,riding);
        if(next is null)return Outcome.Full;
        acquired=next.Cells.Single(c=>!Cells.Any(old=>old.Box==c.Box&&old.Slot==c.Slot));
        return Outcome.Ok;
    }

    // Allocate a new cell only; the merchant and pickup paths choose their
    // own merge policy before using this primitive. GM grants are unchanged.
    internal CharacterInventory? AddDrop(MapItemReward item, int bagCapacity,RidingItemAttributes? riding=null)
    {
        if (!item.IsValid || bagCapacity is < 1 or > 1024) return null;
        var occupied = Cells.Where(c => c.Box == 9).Select(c => (int)c.Slot).ToHashSet();
        for (int slot = 0; slot < bagCapacity; slot++)
            if (!occupied.Contains(slot))
                return new CharacterInventory(Cells.Append(new CharacterItemCell(9, (ushort)slot, item.ItemId, item.Lot){Riding=riding}).ToArray()).Copy();
        return null;
    }

    // Zone.c sp_ItemReloc and sp_NC_ITEM_SPLIT_REQ. Only plain bag cells
    // are represented; per-instance attributes and storage boxes are separate.
    // A non-null splitLot means a strict split into an empty slot.
    public Outcome PlanBagRelocation(ushort source,ushort destination,InventoryItemCatalog? catalog,
        int capacity,uint? splitLot,out CharacterInventory? next,out bool exchange)
    {
        next=null;exchange=false;
        if(capacity is <1 or >1024||source>=capacity||destination>=capacity||source==destination)
            return Outcome.Invalid;
        var item=Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==source);
        var other=Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==destination);
        if(item is null)return Outcome.Missing;
        if(item.Riding?.DuringRide==true||other?.Riding?.DuringRide==true)return Outcome.Invalid;
        var def=catalog?.Find(item.ItemId);
        bool stack=def is not null&&PlainMerchantItem.IsStack(def);
        int maximum=def?.MaxLot??0;
        CharacterItemCell? left;
        CharacterItemCell right;
        if(splitLot is uint lot)
        {
            if(other is not null||!stack||item.Lot>maximum||lot==0||lot>=(uint)item.Lot)
                return Outcome.Invalid;
            left=item with {Lot=item.Lot-(int)lot};
            right=item with {Slot=destination,Lot=(int)lot};
        }
        else if(other is not null&&other.ItemId==item.ItemId&&stack)
        {
            if(item.Lot>maximum||other.Lot>maximum)return Outcome.Invalid;
            if(other.Lot==maximum)
            {
                // Native same-bag relocation exchanges when destination is full.
                exchange=true;
                left=other with {Slot=source};
                right=item with {Slot=destination};
            }
            else
            {
                int moved=Math.Min(item.Lot,maximum-other.Lot);
                left=moved==item.Lot?null:item with {Lot=item.Lot-moved};
                right=other with {Lot=other.Lot+moved};
            }
        }
        else
        {
            // Identical non-stack items are safe only for reviewed plain
            // single-item layouts; no inferred per-instance attributes.
            if(other?.ItemId==item.ItemId&&
                (def is null||!PlainMerchantItem.IsSingle(def)||item.Lot!=1||other.Lot!=1))
                return Outcome.Invalid;
            exchange=true;
            left=other is null?null:other with {Slot=source};
            right=item with {Slot=destination};
        }
        // Preserve the existing list order for ordinary moves/exchanges.
        // Split adds only its new cell; merge removes only the consumed cell.
        var cells=new List<CharacterItemCell>(Cells.Count+1);
        foreach(var cell in Cells)
        {
            if(cell==item)
            {
                if(exchange)cells.Add(right);
                else if(left is not null)cells.Add(left);
            }
            else if(cell==other)
            {
                if(exchange&&left is not null)cells.Add(left);
                else if(!exchange)cells.Add(right);
            }
            else cells.Add(cell);
        }
        if(!exchange&&other is null)cells.Add(right);
        next=new CharacterInventory(cells.ToArray()).Copy();
        return Outcome.Ok;
    }

    internal CharacterInventory? MoveBagStack(ushort source,ushort destination)
        =>PlanBagRelocation(source,destination,null,1024,null,out var next,out _)==Outcome.Ok?next:null;
}
