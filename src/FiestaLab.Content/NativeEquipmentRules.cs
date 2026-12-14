using Fiesta.Collab.Core.Models;

namespace FiestaLab.Content;

// NA2016 ItemInfoServer.ISET_Index -> ItemServerEquipTypeInfo.
// Zone.c eec_Column initialization (603153–603182) maps equip enums
// to the actual SHN fields. Flag 1 is allowed, flag 2 is exclusive.
public sealed class NativeEquipmentRules
{
    private static readonly (ushort Slot,string Column)[] Columns=
    {
        (1,"Equ_Head"),(6,"Equ_Neckles"),(7,"Equ_Body"),(8,"Equ_AccBody"),
        (9,"Equ_AccBack"),(10,"Equ_LeftHand"),(11,"Equ_AccLeftHand"),
        (12,"Equ_RightHand"),(13,"Equ_AccRightHand"),(14,"Equ_Bracelet"),
        (15,"Equ_RingA"),(16,"Equ_RingB"),(17,"Equ_CosEff"),(18,"Equ_AccHip"),
        (19,"Equ_Pant"),(20,"Equ_AccPant"),(21,"Equ_Boot"),(22,"Equ_AccBoot"),
        (23,"Equ_Ear"),(24,"Equ_AccMouth"),(25,"Equ_MiniMon"),(26,"Equ_AccEye"),
        (27,"Equ_AccHead"),(28,"Equ_MiniMon_R"),(29,"Equ_AccShield")
    };
    private readonly Dictionary<int,byte[]> profiles;
    private readonly Dictionary<ushort,int> itemProfiles;
    private NativeEquipmentRules(Dictionary<int,byte[]> profiles,Dictionary<ushort,int> itemProfiles)
    {this.profiles=profiles;this.itemProfiles=itemProfiles;}
    public int ProfileCount=>profiles.Count;
    public int? Profile(ushort itemId)=>itemProfiles.TryGetValue(itemId,out int id)?id:null;
    public int Flag(int profile,int slot)=>slot is >=1 and <=29&&profiles.TryGetValue(profile,out var flags)?flags[slot]:0;

    // eec_EquipLocation: scan native enum order, prefer first empty
    // allowed slot, else first allowed occupied slot.
    public ushort? SelectSlot(ushort itemId,CharacterInventory inventory)
    {
        if(Profile(itemId) is not int profile)return null;
        ushort? first=null;
        foreach(var (slot,_) in Columns)
        {
            if(Flag(profile,slot)!=1)continue;
            first??=slot;
            if(!inventory.Cells.Any(c=>c.Box==8&&c.Slot==slot))return slot;
        }
        return first;
    }

    // eec_ConflictWithNewEquip and eec_ConflictWithOldEquip: both
    // directions matter. A same-position replacement is handled separately.
    public bool? Conflicts(ushort incoming,ushort destination,CharacterItemCell worn)
    {
        if(Profile(incoming) is not int next||Profile(worn.ItemId) is not int old)return null;
        return worn.Slot!=destination&&(Flag(next,worn.Slot)==2||Flag(old,destination)==2);
    }

    public static NativeEquipmentRules FromTables(InventoryItemCatalog items,TableEntry server,TableEntry matrix)
    {
        if(server.Schema.TableName!="ItemInfoServer"||matrix.Schema.TableName!="ItemServerEquipTypeInfo"||
            server.Schema.SourceFormat!="shn"||matrix.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected native equipment table");
        var profiles=new Dictionary<int,byte[]>();
        foreach(var row in matrix.Rows)
        {
            int id=MobCatalog.Number(row,"ISET_Index");
            var flags=new byte[30];
            foreach(var (slot,column) in Columns)
            {
                int flag=MobCatalog.Number(row,column);
                if(flag is <0 or >2)throw new InvalidDataException("Invalid equipment flag "+column);
                flags[slot]=(byte)flag;
            }
            if(id<0||!profiles.TryAdd(id,flags))throw new InvalidDataException("Invalid equipment profile");
        }
        if(profiles.Count==0)throw new InvalidDataException("Empty equipment matrix");
        var itemProfiles=new Dictionary<ushort,int>();
        var ids=new HashSet<int>();
        foreach(var row in server.Rows)
        {
            int id=MobCatalog.Number(row,"ID");
            if(!ids.Add(id))throw new InvalidDataException("Duplicate ItemInfoServer ID");
            if(id<0||id>=ushort.MaxValue||items.Find((ushort)id) is not {} item)continue;
            if(!row.TryGetValue("InxName",out var name)||name is not string index)
                throw new InvalidDataException("Missing ItemInfoServer index");
            if(!index.Equals(item.IndexName,StringComparison.OrdinalIgnoreCase))continue;
            int profile=MobCatalog.Number(row,"ISET_Index");
            // Do not infer a rule for a missing/mismatched server definition.
            if(profiles.ContainsKey(profile))itemProfiles.Add(item.Id,profile);
        }
        return new(profiles,itemProfiles);
    }
}
