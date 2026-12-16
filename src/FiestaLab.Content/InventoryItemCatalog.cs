using Fiesta.Emu.Zone.Data;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// The minimum item definition for P1. Keep raw equip and class codes; no inferred combat modifiers.
public sealed record InventoryItemDefinition(ushort Id, string IndexName, int ItemClass,
    int EquipCode, int UseClass, int RequiredLevel)
{
    public int? MinPhysical { get; init; }
    public int? MaxPhysical { get; init; }
    public int? PhysicalArmour { get; init; }
    public int? ShieldAc { get; init; }
    public int? BasicUpgradeIndex { get; init; }
    public int? MinMagic { get; init; }
    public int? MaxMagic { get; init; }
    public int? MagicArmour { get; init; }
    public int? MagicAim { get; init; }
    public int? MagicEvasion { get; init; }
    public int? AttackRange { get; init; }
    public int? Aim { get; init; }
    public int? Evasion { get; init; }
    public int? AttackSpeed { get; init; }
    public int? WeaponType { get; init; }
    public int? TwoHand { get; init; }
    public int? MaxLot { get; init; }
    public int? ItemType { get; init; }
    public long? BuyPrice { get; init; }
    public long? SellPrice { get; init; }
    public int? BelongType { get; init; }
    public int? BuyDemandLevel { get; init; }
    public string? ItemUseSkill { get; init; }
    public RidingMovementDefinition? ClassicRide {get;init;}
    public bool BindOnRide {get;init;}
    public RidingItemAttributes? NewRidingAttributes=>ClassicRide?.Classic is {} rules?new(rules.InitialHunger):null;
}

public sealed class InventoryItemCatalog
{
    private readonly Dictionary<ushort, InventoryItemDefinition> items;
    private readonly Dictionary<int, HashSet<int>> allowed;
    private readonly HashSet<int> classes;
    private readonly HashSet<ushort> ambiguous;
    private readonly Dictionary<string, InventoryItemDefinition> byIndex;
    private IReadOnlyDictionary<int,bool>? npcSalePermissions;
    private IReadOnlyDictionary<int,bool>? dropPermissions;
    private IReadOnlyDictionary<int,bool>? putOnBinding;
    public void ConfigureClassicRiding(MountMovementCatalog? mounts)
    {
        if(mounts is null)return;
        foreach(var ride in mounts.ClassicRides)
            if(FindByIndex(ride.ItemIndex) is {ItemClass:23,MaxLot:1} item)
            {
                var updated=item with {ClassicRide=ride,BindOnRide=item.BelongType is int bt&&putOnBinding?.GetValueOrDefault(bt)==true};
                items[item.Id]=updated;byIndex[item.IndexName]=updated;
            }
    }
    private IReadOnlyDictionary<int,bool>? movingShotProfiles;
    public int WeaponAttributeCount=>movingShotProfiles?.Count??0;
    public int MovingShotTypeCount=>movingShotProfiles?.Values.Count(v=>v)??0;
    private readonly Dictionary<ushort,NativeItemReset> itemResets=new();
    public NativeItemReset? ResetFunction(ushort itemId)=>itemResets.TryGetValue(itemId,out var function)?function:null;
    internal void LoadResetFunctions(string path)
    {
        if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException("ItemUseFunction too large");
        var table=ShineTable.ParseFile(path).Single(t=>t.Name.Equals("ItemUseFunction",StringComparison.OrdinalIgnoreCase));
        foreach(var row in table.Rows)
        {
            var function=table.Get(row,"UseFunction") switch {
                "StatClearStat"=>NativeItemReset.FreeStats,
                "StatClearEmpow"=>NativeItemReset.Empowerment,
                _=>(NativeItemReset?)null
            };
            if(function is null)continue;
            var item=FindByIndex(table.Get(row,"ItemIndex"))??
                throw new InvalidDataException("Unknown item in reset function table");
            if(!itemResets.TryAdd(item.Id,function.Value))
                throw new InvalidDataException("Duplicate reset function item");
        }
    }

    public ItemUseEffectCatalog? UseEffects { get; private set; }
    public NativeEquipmentRules? EquipmentRules { get; private set; }
    public NativeBraceletUpgradeCatalog? BraceletUpgrades { get; private set; }
    public NativeGradeOptionCatalog? GradeOptions { get; private set; }
    public NativeGradeBonus GradeBonus(ushort id)=>Find(id) is {} item?GradeOptions?.Find(item.IndexName)??default:default;
    public NativeBraceletBonus? BraceletBase(ushort id)=>Find(id) is {ItemClass:38,BasicUpgradeIndex:int index}
        ?BraceletUpgrades?.AtZero(index):null;
    public int Count => items.Count;
    public IReadOnlyList<ushort> AmbiguousIds => ambiguous.Order().ToArray();
    public int ClassCount => classes.Count;
    public int UseClassCount => allowed.Count;
    private InventoryItemCatalog(Dictionary<ushort, InventoryItemDefinition> items,
        Dictionary<int, HashSet<int>> allowed, HashSet<int> classes, HashSet<ushort> ambiguous)
    {
        this.items = items; this.allowed = allowed; this.classes = classes; this.ambiguous = ambiguous;
        byIndex = items.Values.GroupBy(i => i.IndexName, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single(), StringComparer.OrdinalIgnoreCase);
    }

    public InventoryItemDefinition? Find(ushort id) =>
        ambiguous.Contains(id) ? null : items.GetValueOrDefault(id);

    public InventoryItemDefinition? FindByIndex(string index) => byIndex.GetValueOrDefault(index);

    // Zone ItemBelongAttribute reads ItemInfo.BT_Inx; IA_CanNpcSell reads
    // BelongTypeInfo.NoSell. Do not equate bound or non-tradable with non-sellable.
    public bool CanNpcSell(ushort id) =>
        Find(id) is {BelongType:int bt,SellPrice:>0} &&
        npcSalePermissions?.GetValueOrDefault(bt)==true;

    // Zone.c 455038–455051: a put-on-bind item that has not yet been
    // bound uses authority row zero. Only represented instance attributes
    // may supply that flag; the old plain item policy remains conservative.
    public bool CanDrop(ushort id)=>CanDrop(id,null);
    public bool CanDrop(ushort id,bool? bound)
    {
        if(Find(id) is not {BelongType:int bt})return false;
        if(bound==false&&putOnBinding?.GetValueOrDefault(bt)==true)bt=0;
        return dropPermissions?.GetValueOrDefault(bt)==true;
    }

    private static IReadOnlyDictionary<int,bool> ReadDropPermissions(TableEntry table)
    {
        if(table.Schema.TableName!="BelongTypeInfo"||table.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected item authority table");
        var rules=new Dictionary<int,bool>();
        foreach(var row in table.Rows)
        {
            int id=MobCatalog.Number(row,"BT_Inx"),noDrop=MobCatalog.Number(row,"NoDrop");
            if(id<0||noDrop is not (0 or 1)||!rules.TryAdd(id,noDrop==0))
                throw new InvalidDataException("Invalid item drop authority");
        }
        if(rules.Count==0)throw new InvalidDataException("Missing item drop authority");
        return new System.Collections.ObjectModel.ReadOnlyDictionary<int,bool>(rules);
    }

    public static IReadOnlyDictionary<int,bool> ReadNpcSalePermissions(TableEntry table)
    {
        if(table.Schema.TableName!="BelongTypeInfo" || table.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected item authority table");
        var rules=new Dictionary<int,bool>();
        foreach(var row in table.Rows)
        {
            int id=MobCatalog.Number(row,"BT_Inx");
            int noSell=MobCatalog.Number(row,"NoSell");
            if(id<0 || noSell is not (0 or 1) || !rules.TryAdd(id,noSell==0))
                throw new InvalidDataException("Invalid item sale authority");
        }
        if(rules.Count==0) throw new InvalidDataException("Missing item sale authority");
        return new System.Collections.ObjectModel.ReadOnlyDictionary<int,bool>(rules);
    }

    // Zone.c so_ply_WeaponSpeedSet chooses slot 12 before slot 10 and
    // uses ItemInfo.AtkSpeed; the original bare-hand default is 1000 ms.
    // Zone.c 478720–478797 joins ItemInfo.WeaponType to WeaponAttrib,
    // and 165818 ORs the flags of active worn equipment.
    public static IReadOnlyDictionary<int,bool> ReadMovingShotProfiles(TableEntry table)
    {
        if(table.Schema.TableName!="WeaponAttrib"||table.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected weapon attribute table");
        var profiles=new Dictionary<int,bool>();
        foreach(var row in table.Rows)
        {
            int type=MobCatalog.Number(row,"WeaponType"),moving=MobCatalog.Number(row,"IsUsableInMoving");
            if(type<0||moving is not (0 or 1)||!profiles.TryAdd(type,moving==1))
                throw new InvalidDataException("Invalid weapon movement attribute");
        }
        if(profiles.Count==0)throw new InvalidDataException("Empty weapon attribute table");
        return new System.Collections.ObjectModel.ReadOnlyDictionary<int,bool>(profiles);
    }

    public bool CanAttackWhileMoving(CharacterInventory inventory)
    {
        if(movingShotProfiles is null)return false;
        var right=inventory.Cells.SingleOrDefault(c=>c.Box==8&&c.Slot==12);
        bool skipLeft=right is not null&&EquipmentRules?.Profile(right.ItemId) is int profile&&
            EquipmentRules.Flag(profile,10)==2;
        return inventory.Cells.Any(c=>c.Box==8&&!(skipLeft&&c.Slot==10)&&
            Find(c.ItemId)?.WeaponType is int type&&movingShotProfiles.GetValueOrDefault(type));
    }

    // Zone.c 48589–48618, so_ply_WeaponSpeedSet: slot 12 wins whenever
    // occupied; only an empty right-hand slot selects slot 10. The native
    // bashinterval is in milliseconds (smo_ply_NextBashTime, 278355–278374).
    private const ushort NativeUnarmedBashIntervalMs = 1000;

    public ushort NormalAttackIntervalMs(CharacterInventory inventory)
    {
        var selected = inventory.Cells.SingleOrDefault(c => c.Box == 8 && c.Slot == 12)
            ?? inventory.Cells.SingleOrDefault(c => c.Box == 8 && c.Slot == 10);
        return selected is not null &&
            Find(selected.ItemId) is { ItemClass: 5, AttackSpeed: >= 0 and <= ushort.MaxValue } weapon
            ? (ushort)weapon.AttackSpeed.Value : NativeUnarmedBashIntervalMs;
    }

    public bool CanUse(ushort id,int classId,int level) =>
        Find(id) is { } item && level > 0 &&
        level >= item.RequiredLevel && classes.Contains(classId) &&
        allowed.TryGetValue(item.UseClass, out var set) && set.Contains(classId);

    public bool CanEquip(ushort id,int classId,int level) => Find(id) is {EquipCode:>0} && CanUse(id,classId,level);

    public static async Task<InventoryItemCatalog> LoadAsync(string directory)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        async Task<TableEntry> Read(string name)
        {
            string path = Path.Combine(directory, name + ".shn");
            if (new FileInfo(path).Length is <= 36 or > 16 * 1024 * 1024 || !parser.CanHandle(path))
                throw new InvalidDataException("Unexpected item table envelope: " + name);
            var tables = await parser.ReadAsync(path);
            if (tables.Count != 1) throw new InvalidDataException("Expected one item table");
            return tables[0];
        }
        var catalog=FromTables(await Read("ItemInfo"), await Read("UseClassTypeInfo"), await Read("ClassName"),
            File.Exists(Path.Combine(directory,"WeaponAttrib.shn"))?await Read("WeaponAttrib"):null,
            File.Exists(Path.Combine(directory,"BelongTypeInfo.shn"))?await Read("BelongTypeInfo"):null);
        if(File.Exists(Path.Combine(directory,"ItemServerEquipTypeInfo.shn")))
            catalog.EquipmentRules=NativeEquipmentRules.FromTables(catalog,
                await Read("ItemInfoServer"),await Read("ItemServerEquipTypeInfo"));
        if(File.Exists(Path.Combine(directory,"BRAccUpgradeInfo.shn")))
            catalog.BraceletUpgrades=NativeBraceletUpgradeCatalog.FromTable(await Read("BRAccUpgradeInfo"));
        if(File.Exists(Path.Combine(directory,"GradeItemOption.shn")))
            catalog.GradeOptions=NativeGradeOptionCatalog.FromTable(await Read("GradeItemOption"));
        if(File.Exists(Path.Combine(directory,"ItemUseEffect.shn")))
            catalog.UseEffects=ItemUseEffectCatalog.FromTable(await Read("ItemUseEffect"));
        var useFunctions=Path.Combine(directory,"World","ItemUseFunction.txt");
        if(File.Exists(useFunctions))catalog.LoadResetFunctions(useFunctions);
        return catalog;
    }

    public static InventoryItemCatalog FromTables(TableEntry itemTable, TableEntry matrix, TableEntry classTable,
        TableEntry? weaponAttributes=null,TableEntry? authority=null)
    {
        if (itemTable.Schema.TableName != "ItemInfo" || matrix.Schema.TableName != "UseClassTypeInfo" ||
            classTable.Schema.TableName != "ClassName" ||
            new[] { itemTable, matrix, classTable }.Any(t => t.Schema.SourceFormat != "shn"))
            throw new InvalidDataException("Unexpected item table identity");

        // Positional ClassID mapping follows the reviewed ik-fiesta-emu-zone EquipmentCatalog.
        // Check the reference class IDs fit the matrix; do not infer permissions from item names.
        var columns = matrix.Schema.Columns.Where(c => c.Name != "UseClass").Select(c => c.Name).ToArray();
        if (!matrix.Schema.Columns.Any(c => c.Name == "UseClass") || columns.Length == 0)
            throw new InvalidDataException("Missing class matrix");
        var classes = new HashSet<int>();
        foreach (var row in classTable.Rows)
        {
            int id = MobCatalog.Number(row, "ClassID");
            if (id == 0) continue;
            if (id < 0 || !classes.Add(id))
                throw new InvalidDataException("Invalid class ID");
        }
        if (classes.Count == 0) throw new InvalidDataException("Empty class catalogue");
        var allowed = new Dictionary<int, HashSet<int>>();
        foreach (var row in matrix.Rows)
        {
            int code = MobCatalog.Number(row, "UseClass");
            var set = new HashSet<int>();
            for (int i = 0; i < columns.Length; i++)
                if (MobCatalog.Number(row, columns[i]) != 0 && classes.Contains(i + 1)) set.Add(i + 1);
            if (!allowed.TryAdd(code, set)) throw new InvalidDataException("Duplicate class matrix code");
        }
        if (allowed.Count == 0) throw new InvalidDataException("Empty class matrix");
        var items = new Dictionary<ushort, InventoryItemDefinition>();
        var ambiguous = new HashSet<ushort>();
        foreach (var row in itemTable.Rows)
        {
            int id = MobCatalog.Number(row, "ID");
            if (id < 0 || id >= ushort.MaxValue) continue; // not representable in the existing cell model
            if (!row.TryGetValue("InxName", out var raw) || raw is not string index)
                throw new InvalidDataException("Missing item index");
            if (string.IsNullOrWhiteSpace(index)) continue;
            var def = new InventoryItemDefinition((ushort)id, index, MobCatalog.Number(row, "Class"),
                MobCatalog.Number(row, "Equip"), MobCatalog.Number(row, "UseClass"), MobCatalog.Number(row, "DemandLv"));
            int? ReadOptional(string key) => row.ContainsKey(key) ? MobCatalog.Number(row,key) : null;
            // Price is a native unsigned 32-bit field; keep values above Int32.MaxValue representable.
            long? ReadPrice(string key) => !row.TryGetValue(key,out var v) ? null : v switch
            {
                byte n=>n, ushort n=>n, uint n=>n, int n when n>=0=>n,
                long n when n>=0 && n<=uint.MaxValue=>n,
                ulong n when n<=uint.MaxValue=>(long)n,
                _=>throw new InvalidDataException("Invalid "+key)
            };
            def = def with { MinPhysical = ReadOptional("MinWC"), MaxPhysical = ReadOptional("MaxWC"),
                PhysicalArmour = ReadOptional("AC"), ShieldAc=ReadOptional("ShieldAC"), AttackRange = ReadOptional("Range"),
                BasicUpgradeIndex=ReadOptional("BasicUpInx"),
                MinMagic = ReadOptional("MinMA"), MaxMagic = ReadOptional("MaxMA"),
                MagicArmour = ReadOptional("MR"), MagicAim = ReadOptional("MH"), MagicEvasion = ReadOptional("MB"),
                Aim=ReadOptional("TH"), Evasion=ReadOptional("TB"), AttackSpeed=ReadOptional("AtkSpeed"),WeaponType=ReadOptional("WeaponType"),TwoHand=ReadOptional("TwoHand"),
                MaxLot=ReadOptional("MaxLot"),ItemType=ReadOptional("Type"),
                BuyPrice=ReadPrice("BuyPrice"),BuyDemandLevel=ReadOptional("BuyDemandLv"),
                SellPrice=ReadPrice("SellPrice"),BelongType=ReadOptional("BT_Inx"),
                ItemUseSkill=row.TryGetValue("ItemUseSkill",out var useSkill) && useSkill is string skillName
                    ? skillName : null };
            if (!items.TryAdd(def.Id, def)) ambiguous.Add(def.Id);
        }
        foreach (ushort id in ambiguous) items.Remove(id);
        if (items.Count == 0) throw new InvalidDataException("Empty item catalogue");
        var catalog=new InventoryItemCatalog(items,allowed,classes,ambiguous)
            {movingShotProfiles=weaponAttributes is null?null:ReadMovingShotProfiles(weaponAttributes)};
        if(authority is not null)
        {
            catalog.npcSalePermissions=ReadNpcSalePermissions(authority);
            catalog.dropPermissions=ReadDropPermissions(authority);
            catalog.putOnBinding=authority.Rows.ToDictionary(row=>MobCatalog.Number(row,"BT_Inx"),row=>MobCatalog.Number(row,"PutOnBelonged")!=0);
        }
        return catalog;
    }
}
