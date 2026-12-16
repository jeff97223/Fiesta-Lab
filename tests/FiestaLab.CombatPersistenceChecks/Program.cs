using FiestaLab.Core;
using FiestaLab.EmuZone;
using FiestaLab.Content;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
bool Reject<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (Exception e) when (e is T) { return true; }
}
ColumnDefinition Text() => new() { Name = "InxName", Type = ColumnType.String, Length = 32, SourceTypeCode = 9 };
ColumnDefinition Num(string n) => new() { Name = n, Type = ColumnType.UInt32, Length = 4, SourceTypeCode = 3 };
TableEntry Make(string name, string[] fields, params Dictionary<string, object?>[] rows) => new()
{
    Schema = new TableSchema { TableName = name, SourceFormat = "shn",
        Columns = [Text(), .. fields.Select(Num)],
        Metadata = new() { ["cryptHeader"] = Convert.ToBase64String(new byte[32]), ["header"] = 1818316900u } },
    Rows = rows
};
Dictionary<string, object?> Info(uint id, string name, uint hp, uint npc = 0, uint type = 3) =>
    new() { ["InxName"] = name, ["ID"] = id, ["Level"] = 60u, ["MaxHP"] = hp, ["IsNPC"] = npc, ["Type"] = type };
Dictionary<string, object?> Server(uint id, string name, uint con, uint ac, uint xp = 17, uint detect = 0) =>
    new() { ["InxName"] = name, ["ID"] = id, ["Con"] = con, ["AC"] = ac, ["MonEXP"] = xp, ["EnemyDetectType"] = detect, ["DetectCha"] = 100u, ["CutInterval"] = 500u, ["CutNonAT"] = 20000u, ["FollowCha"] = 1500u, ["WalkChase"] = 80u, ["ResetInterval"] = 0u, ["Return2Regen"] = 1u };
ColumnDefinition Col(string name, int type, int length) => new()
{
    Name = name, SourceTypeCode = type, Length = length,
    Type = type == 9 ? ColumnType.String : length == 2 ? ColumnType.UInt16 : ColumnType.UInt32
};
TableEntry Table(string name, IReadOnlyList<ColumnDefinition> cols, params Dictionary<string, object?>[] rows) => new()
{
    Schema = new TableSchema { TableName = name, SourceFormat = "shn", Columns = cols,
        Metadata = new() { ["cryptHeader"] = Convert.ToBase64String(new byte[32]), ["header"] = 1818316900u } },
    Rows = rows
};
ColumnDefinition[] cols = [
    Col("ID", 3, 4), Col("InxName", 9, 33), Col("Skill", 9, 32), Col("AtkSpd", 2, 2),
    Col("BlastRate", 2, 2), Col("AtkDly", 2, 2), Col("SwingTime", 2, 2), Col("HitTime", 2, 2),
    Col("AtkType", 11, 4), Col("MinWC", 3, 4), Col("MaxWC", 3, 4), Col("TH", 2, 2),
    Col("MinMA", 3, 4), Col("MaxMA", 3, 4), Col("MH", 2, 2), Col("Range", 2, 2),
    Col("MopAttackTarget", 11, 4), Col("HitType", 11, 4), Col("StaName", 9, 33),
    Col("StaStrength", 2, 2), Col("StaRate", 2, 2), Col("AggroInitialize", 2, 2)
];
Dictionary<string, object?> Attack(uint id, string name, string skill = "-", uint hit = 0)
{
    var r = cols.ToDictionary(c => c.Name, c => c.Type == ColumnType.String ? (object?)"" :
        c.Type == ColumnType.UInt16 ? (object)(ushort)0 : 0u);
    r["ID"] = id; r["InxName"] = name; r["Skill"] = skill; r["HitType"] = hit;
    r["MinWC"] = 10u; r["MaxWC"] = 20u; r["MinMA"] = 30u; r["MaxMA"] = 40u;
    r["SwingTime"] = (ushort)1000; r["HitTime"] = (ushort)500; r["Range"] = (ushort)35;
    return r;
}

var info = Info(0, "RespawnFixture", 200);
var server = Server(0, "RespawnFixture", 150, 120, 17);
var weapon = Attack(0, "RespawnFixture");
weapon["MinWC"] = 400u; weapon["MaxWC"] = 400u; weapon["Range"] = (ushort)10;
string[] ic = ["ID", "Level", "MaxHP", "IsNPC", "Type"], sc = ["ID", "Con", "AC", "MonEXP", "EnemyDetectType", "DetectCha", "CutInterval", "CutNonAT", "FollowCha", "WalkChase", "ResetInterval", "Return2Regen"];
var mobs = MobCatalog.FromTables(Make("MobInfo", ic, info), Make("MobInfoServer", sc, server));
var weapons = MobWeaponCatalog.FromTable(Table("MobWeapon", cols, weapon), mobs);
var nav = new ToggleNavigation();
int created = 0;
CatalogCombatMap Map(int id) => MapWithReward(id, null);
CatalogCombatMap MapWithReward(int id, MapItemReward? reward)
{
    created++;
    var map = new CatalogCombatMap(id,64,mobs,weapons,nav,(_,_,_) => true,
        _ => new PlayerAttackRules(50,5,1000), _ => new(60,300,400,400),
        _ => new(60,150,120), (_,w) => new MobRuntimeRules(300,w.Range,new(3,10,5),new(2,5),1,reward is null,10) { ItemDrop=reward },500);
    map.Spawn(1,"RespawnFixture",new(0,0));
    return map;
}
CatalogCombatWorld World()
{
    var w=new CatalogCombatWorld(Map);
    w.Register(1); w.Register(2);
    return w;
}
var root=Path.Combine(Path.GetTempPath(),"fiesta-combat-save-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var store=new JsonCombatCharacterStore(root);
    var world=World();
    var sessions=new CombatCharacterSessions(world,store);
    File.WriteAllText(Path.Combine(root,"1.json"),"legacy untouched");
    Check(sessions.Create(1,1,new(10,0),1000)==Outcome.Ok && world.LoadedCount==0, "create without loading map");
    Check(File.ReadAllText(Path.Combine(root,"1.json"))=="legacy untouched", "separate legacy storage");
    Check(sessions.Create(1,1,new(10,0),1000)==Outcome.Invalid && sessions.Create(2,99,new(0,0),100)==Outcome.Invalid, "duplicate and unknown map rejected");
    Check(sessions.Create(2,1,new(1000001,0),100)==Outcome.Invalid && sessions.Create(2,1,new(0,0),0)==Outcome.Invalid, "invalid creation fields");
    Check(sessions.Connect(99,1)==Outcome.Missing && sessions.Connect(1,0)==Outcome.Invalid, "absent character and invalid handle");
    Check(sessions.Connect(1,1)==Outcome.Ok && world.LoadedCount==1, "connect restores and loads map");
    var r=world.RouteOf(1)!.Value;
    Check(sessions.Connect(1,2)==Outcome.Invalid && world.PlayerCount==1, "duplicate connection refused");
    world.Attack(r,1,0);
    world.Tick(0); world.Tick(2);
    var kill=world.Attack(r,1,5).Hit ?? throw new Exception("Missing kill");
    Check(kill.Killed && world.Loot(r,kill.DropId!.Value,10)==Outcome.Ok && world.Capture(r).State.Hp==842, "combat produces persistent state");
    Check(world.Transfer(r,2,1,new(10,0))==Outcome.Ok, "transfer before save");
    var r2=world.RouteOf(1)!.Value;
    Check(sessions.Checkpoint(r)==Outcome.Missing && sessions.Disconnect(r)==Outcome.Missing && world.PlayerCount==1, "stale route cannot save or disconnect");
    Check(sessions.Checkpoint(r2)==Outcome.Ok && world.PlayerCount==1, "checkpoint retains session");
    var saved=store.Load(1) ?? throw new Exception("Missing save");
    Check(saved.MapId==2 && saved.X==10 && saved.Hp==842 && saved.MaxHp==1000 && saved.Experience==17 && saved.Items==1 && saved.RemainingCooldown==5, "all scalar fields saved at world time");
    Check(sessions.Disconnect(r2)==Outcome.Ok && world.PlayerCount==0, "save before disconnect");
    Check(sessions.Connect(1,1)==Outcome.Ok, "reconnect same process");
    var r3=world.RouteOf(1)!.Value;
    Check(r3.Identity.Session>r2.Identity.Session && world.Capture(r3).State.NextAttack==10, "new generation and remaining delay restored");
    var failure=new CombatCharacterSessions(world,new FailingStore(store));
    Check(Reject<IOException>(()=>failure.Disconnect(r3)) && world.RouteOf(1)==r3 && world.Capture(r3).State.Hp==842, "failed save retains live character");
    Check(sessions.Disconnect(r3)==Outcome.Ok, "retry with healthy store");
    var restarted=World(); restarted.Tick(1000);
    var resumed=new CombatCharacterSessions(restarted,new JsonCombatCharacterStore(root));
    Check(resumed.Connect(1,7)==Outcome.Ok && restarted.LoadedCount==1, "restart restores only saved map");
    var rr=restarted.RouteOf(1)!.Value;
    var state=restarted.Capture(rr).State;
    Check(rr.MapId==2 && state.Hp==842 && state.Progress==new MapPlayerProgress(17,1) && state.NextAttack==1005, "restart rebases deadline not old absolute clock");
    Check(restarted.Attack(rr,1,1004).Outcome==Outcome.Cooldown && restarted.Attack(rr,1,1005).Hit?.AppliedDamage==158, "restart cannot bypass saved cooldown");
    Check(resumed.Checkpoint(rr)==Outcome.Ok && store.Load(1)!.RemainingCooldown==5, "checkpoint after new attack");
    var dead=World(); var ds=new CombatCharacterSessions(dead,store);
    Check(ds.Create(3,1,new(10,0),10)==Outcome.Ok && ds.Connect(3,3)==Outcome.Ok, "second character");
    var dr=dead.RouteOf(3)!.Value;
    dead.Attack(dr,1,0); dead.Tick(0); dead.Tick(2);
    Check(dead.Capture(dr).State.Hp==0 && ds.Disconnect(dr)==Outcome.Ok && ds.Connect(3,3)==Outcome.Ok, "dead player saved and restored");
    Check(dead.Attack(dead.RouteOf(3)!.Value,1,5).Outcome==Outcome.Missing, "dead state stays dead");
    Check(Reject<InvalidDataException>(()=>store.Create(saved with {CharacterId=4,Hp=1001})), "invalid HP rejected");
    Check(Reject<InvalidDataException>(()=>store.Create(saved with {CharacterId=4,Version=1})), "legacy schema rejected");
    Check(Reject<FileNotFoundException>(()=>store.Save(saved with {CharacterId=99})), "save cannot silently create");
    var dir=Path.Combine(root,"combat-v2");
    File.WriteAllText(Path.Combine(dir,"4.json"),"{bad json");
    Check(Reject<InvalidDataException>(()=>store.Load(4)), "corrupt JSON rejected");
    File.Copy(Path.Combine(dir,"1.json"),Path.Combine(dir,"5.json"));
    Check(Reject<InvalidDataException>(()=>store.Load(5)), "mismatched character ID rejected");
    File.WriteAllText(Path.Combine(dir,"6.json"),new string('x',17000));
    Check(Reject<InvalidDataException>(()=>store.Load(6)), "oversized file rejected");
    Check(!Directory.EnumerateFiles(dir,"*.tmp").Any(), "no temporary files after writes");
    // Account-to-character boundary, reusing the existing combat persistence and world.
    var rosterWorld = World();
    var roster = new AccountCharacterRoster(root, rosterWorld, store);
    Check(roster.Create(101,1,0,10,"First",1,new(10,0),1000)==Outcome.Ok &&
          roster.Create(202,1,0,11,"Second",1,new(10,0),1000)==Outcome.Ok, "create characters bound to separate accounts");
    Check(roster.List(101,1).Single().CharacterId==10 && roster.List(202,1).Single().CharacterId==11 &&
          roster.List(101,2).Count==0 && roster.List(999,1).Count==0, "account and world isolate character lists");
    Check(roster.Create(101,1,0,12,"Third",1,new(10,0),1000)==Outcome.Invalid &&
          roster.Create(202,1,1,10,"Third",1,new(10,0),1000)==Outcome.Invalid &&
          roster.Create(202,1,1,12,"first",1,new(10,0),1000)==Outcome.Invalid &&
          roster.Create(101,1,6,12,"Third",1,new(10,0),1000)==Outcome.Invalid &&
          store.Load(12)==null, "reject occupied slot, duplicate ID or name, and out-of-range slot");
    Check(roster.Create(101,1,1,1,"Unowned",1,new(10,0),1000)==Outcome.Invalid &&
          roster.List(101,1).Count==1, "existing unowned snapshot cannot be claimed");
    Check(roster.Connect(999,1,0,8,out _)==Outcome.Missing &&
          roster.Connect(101,2,0,8,out _)==Outcome.Missing && rosterWorld.PlayerCount==0, "unauthorized account or world cannot restore a character");
    Check(roster.Connect(101,1,0,8,out var ownedRoute)==Outcome.Ok && ownedRoute.HasValue &&
          ownedRoute.Value.CharacterId==10 && rosterWorld.PlayerCount==1, "selection restores only owned character in existing engine");
    Check(roster.Connect(101,1,0,9,out _)==Outcome.Invalid &&
          roster.Disconnect(202,1,ownedRoute!.Value)==Outcome.Missing &&
          rosterWorld.PlayerCount==1, "duplicate login and cross-account disconnect denied");
    Check(roster.Disconnect(101,1,ownedRoute!.Value)==Outcome.Ok && rosterWorld.PlayerCount==0, "owned character saved and disconnected");
    var rosterRestartWorld = World();
    var rosterRestart = new AccountCharacterRoster(root,rosterRestartWorld,new JsonCombatCharacterStore(root));
    Check(rosterRestart.List(101,1).Single().CharacterId==10 &&
          rosterRestart.Connect(101,1,0,10,out var restoredRoute)==Outcome.Ok &&
          restoredRoute.HasValue && restoredRoute.Value.CharacterId==10 &&
          rosterRestartWorld.PlayerCount==1, "ownership and snapshot survive restart");

    // Real item IDs and lots, distinct from the existing synthetic reward counter.
    var kit = new CharacterStarterKit(1, 50, 2, 3, 0,
        new StarterItem[] { new(1, 100, 1), new(1, 200, 3), new(1, 201, 2) },
        Array.Empty<ushort>(), 100, 10);
    Check(rosterRestart.Create(303,1,0,20,"Inventory",1,new(10,0),1000,
        new CharacterAppearance(0,1,0,0,0,0),kit)==Outcome.Ok, "starter items persisted at creation");
    Check(store.Load(20)!.Inventory!.Cells.Count==3 && store.Load(20)!.Items==0, "inventory and token count distinct");
    Check(rosterRestart.Connect(303,1,0,20,out var invRoute)==Outcome.Ok, "inventory loaded into active route");
    var ir=invRoute!.Value;
    Check(rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.Single(c=>c.Box==8).ItemId==100 &&
        rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.Single(c=>c.ItemId==200).Lot==3, "equipped starter and bag lots restored");
    Check(rosterRestart.MoveOwnedBagStack(101,1,ir,0,5)==Outcome.Missing &&
        rosterRestart.CaptureOwnedInventory(101,1,ir)==null, "inventory ownership enforced");
    Check(rosterRestart.MoveOwnedBagStack(303,1,ir,0,1)==Outcome.Ok &&
        rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.Count==3 &&
        rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.Single(c=>c.ItemId==200) is {Box:9, Slot:1, Lot:3} &&
        rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.Single(c=>c.ItemId==201) is {Box:9, Slot:0, Lot:2},
        "occupied distinct stacks exchange slots and preserve lots without duplication");
    var beforeMissing=rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.ToArray();
    Check(rosterRestart.MoveOwnedBagStack(303,1,ir,9,5)==Outcome.Invalid &&
        rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.SequenceEqual(beforeMissing),
        "missing source leaves inventory unchanged");
    Check(rosterRestart.MoveOwnedBagStack(303,1,ir,1,5)==Outcome.Ok &&
        rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.Single(c=>c.ItemId==200) is {Box:9, Slot:5, Lot:3} &&
        rosterRestart.CaptureOwnedInventory(303,1,ir)!.Cells.Single(c=>c.ItemId==201) is {Box:9, Slot:0, Lot:2},
        "whole stack moves without duplication");
    Check(rosterRestart.Transfer(303,1,ir,2,new(10,0),out var invNext)==Outcome.Ok &&
        rosterRestart.MoveOwnedBagStack(303,1,ir,5,6)==Outcome.Missing, "transfer invalidates stale inventory route");
    Check(rosterRestart.Disconnect(303,1,invNext!.Value)==Outcome.Ok &&
        store.Load(20)!.Inventory!.Cells.Single(c=>c.ItemId==200).Slot==5, "inventory checkpoint after map transfer");
    var invWorld=World();
    var invRestart=new AccountCharacterRoster(root,invWorld,new JsonCombatCharacterStore(root));
    Check(invRestart.Connect(303,1,0,21,out var invRestored)==Outcome.Ok &&
        invRestart.CaptureOwnedInventory(303,1,invRestored!.Value)!.Cells.Count==3 &&
        invRestart.CaptureOwnedInventory(303,1,invRestored!.Value)!.Cells.Single(c=>c.ItemId==200).Slot==5, "restart preserves exact cells, no starter regrant");
    Check(Reject<InvalidDataException>(()=>store.Create(store.Load(20)! with {CharacterId=21,
        Inventory=new CharacterInventory(new CharacterItemCell[]{new(9,0,200,1),new(9,0,201,1)})})), "duplicate inventory cells rejected");
    // Simulate a pre-inventory save, keeping its original roster starter kit.
    Check(invRestart.Disconnect(303,1,invRestored!.Value)==Outcome.Ok, "inventory session closes normally");
    store.Save(store.Load(20)! with {Inventory=null});
    Check(invRestart.Connect(303,1,0,22,out var legacyInventory)==Outcome.Ok &&
        invRestart.CaptureOwnedInventory(303,1,legacyInventory!.Value)!.Cells.Count==3, "legacy snapshot initializes from existing starter kit");
    Check(invRestart.Disconnect(303,1,legacyInventory!.Value)==Outcome.Ok &&
        store.Load(20)!.Inventory is not null, "legacy initialization persisted");

    // SP is a mutable owned resource, not a grant on every connection.
    var spiritStore = new JsonCombatCharacterStore(root);
    Check(spiritStore.Load(20)!.Spirit == new CharacterSpirit(50,50), "starter SP stored");
    var spiritXp = CharacterExperienceCatalog.Parse("#table Common\n#record LevelLimit 3\n#table StatTable\n#columnname level NextExp\n#record 1 10\n#record 2 40\n#record 3 100");
    spiritStore.Save(spiritStore.Load(20)! with { Experience=17, Spirit=null });
    var spiritWorld=World();
    var spiritRoster=new AccountCharacterRoster(root,spiritWorld,spiritStore,spiritXp);
    Check(spiritRoster.Connect(303,1,0,33,out var spiritRoute)==Outcome.Ok &&
          spiritRoster.CaptureOwned(303,1,spiritRoute!.Value) is {Spirit: {Current:50,Maximum:50}, ExperienceBand: {Level:2}},
          "legacy SP migration and level derived from saved XP");
    var sr=spiritRoute!.Value;
    Check(spiritRoster.SpendOwnedSpirit(101,1,sr,1)==Outcome.Missing &&
          spiritRoster.SpendOwnedSpirit(303,1,sr,51)==Outcome.Invalid &&
          spiritRoster.SpendOwnedSpirit(303,1,sr,-1)==Outcome.Invalid &&
          spiritRoster.CaptureOwned(303,1,sr)!.Value.Spirit!.Value.Current==50,
          "invalid or foreign SP costs do not mutate state");
    Check(spiritRoster.SpendOwnedSpirit(303,1,sr,50)==Outcome.Ok &&
          spiritRoster.Transfer(303,1,sr,1,new(10,0),out var spiritNext)==Outcome.Ok &&
          spiritRoster.SpendOwnedSpirit(303,1,sr,1)==Outcome.Missing &&
          spiritRoster.Disconnect(303,1,spiritNext!.Value)==Outcome.Ok,
          "SP spent exactly once and survives map handoff");
    var spiritRestart=new AccountCharacterRoster(root,World(),spiritStore,spiritXp);
    Check(spiritRestart.Connect(303,1,0,34,out var spiritRestored)==Outcome.Ok &&
          spiritRestart.CaptureOwned(303,1,spiritRestored!.Value) is {Spirit: {Current:0,Maximum:50}, ExperienceBand: {Level:2}} &&
          spiritRestart.Disconnect(303,1,spiritRestored!.Value)==Outcome.Ok,
          "zero SP and level survive restart without refill");
    Check(Reject<InvalidDataException>(()=>spiritStore.Create(spiritStore.Load(20)! with {CharacterId=99,
          Spirit=new CharacterSpirit(51,50)})), "invalid persisted SP rejected");

    // Synthetic catalogue mirrors the reviewed ItemInfo / UseClass / ClassName join.
    var itemFields = new[] { "ID","Class","Equip","UseClass","DemandLv" };
    Dictionary<string,object?> Item(uint id, uint group, uint slot, uint use, uint level) =>
        new() { ["InxName"]="Item"+id, ["ID"]=id, ["Class"]=group, ["Equip"]=slot, ["UseClass"]=use, ["DemandLv"]=level };
    var items = Make("ItemInfo",itemFields,Item(100,5,10,1,1),Item(101,5,10,1,1),
        Item(102,5,10,2,1),Item(103,5,10,1,5),Item(200,1,0,1,1),Item(201,1,0,1,1));
    var matrix = Table("UseClassTypeInfo",new[]{Num("UseClass"),Num("Fighter"),Num("Cleric")},
        new Dictionary<string,object?> {["UseClass"]=1u,["Fighter"]=1u,["Cleric"]=1u},
        new Dictionary<string,object?> {["UseClass"]=2u,["Fighter"]=0u,["Cleric"]=1u});
    var names = Table("ClassName",new[]{Num("ClassID")},
        new Dictionary<string,object?> {["ClassID"]=1u},new Dictionary<string,object?> {["ClassID"]=2u});
    var equipment=InventoryItemCatalog.FromTables(items,matrix,names);
    Check(equipment.Count==6 && equipment.CanEquip(100,1,1) && !equipment.CanEquip(102,1,1) &&
        !equipment.CanEquip(103,1,1) && equipment.CanEquip(103,1,5) && !equipment.CanEquip(200,1,1), "item class and level table eligibility");
    var weaponKit=kit with {Items=new StarterItem[]{new(1,100,1),new(1,101,1),new(1,102,1),new(1,103,1),new(1,200,3)}};
    Check(invRestart.Create(404,1,0,22,"Equipment",1,new(10,0),1000,
        new CharacterAppearance(0,1,0,0,0,0),weaponKit)==Outcome.Ok &&
        invRestart.Connect(404,1,0,23,out _)==Outcome.Ok, "equipment character created");
    var er=invWorld.RouteOf(22)!.Value;
    Check(invRestart.EquipOwnedWeapon(303,1,er,0,equipment,1)==Outcome.Missing &&
        invRestart.EquipOwnedWeapon(404,1,er,1,equipment,1)==Outcome.Invalid &&
        invRestart.EquipOwnedWeapon(404,1,er,2,equipment,1)==Outcome.Invalid &&
        invRestart.EquipOwnedWeapon(404,1,er,3,equipment,1)==Outcome.Invalid, "ownership class level and stack respected");
    Check(invRestart.EquipOwnedWeapon(404,1,er,0,equipment,1)==Outcome.Ok &&
        invRestart.CaptureOwnedInventory(404,1,er)!.Cells.Single(x=>x.Box==8).ItemId==101 &&
        invRestart.CaptureOwnedInventory(404,1,er)!.Cells.Single(x=>x.Box==9&&x.Slot==0).ItemId==100, "weapon swap preserves old weapon");
    Check(invRestart.UnequipOwnedWeapon(404,1,er,10,0)==Outcome.Invalid &&
        invRestart.UnequipOwnedWeapon(404,1,er,10,5)==Outcome.Ok &&
        invRestart.CaptureOwnedInventory(404,1,er)!.Cells.All(x=>x.Box==9), "unequip into empty bag slot");
    Check(invRestart.EquipOwnedWeapon(404,1,er,5,equipment,1)==Outcome.Ok &&
        invRestart.Disconnect(404,1,er)==Outcome.Ok, "reequip and save");
    var equipmentWorld=World();
    var equipmentRestart=new AccountCharacterRoster(root,equipmentWorld,new JsonCombatCharacterStore(root));
    Check(equipmentRestart.Connect(404,1,0,24,out var equipmentRoute)==Outcome.Ok &&
        equipmentRestart.CaptureOwnedInventory(404,1,equipmentRoute!.Value)!.Cells.Count==5 &&
        equipmentRestart.CaptureOwnedInventory(404,1,equipmentRoute!.Value)!.Cells.Single(x=>x.Box==8).ItemId==101,
        "changed equipment survives restart without duplication");


    // Exercise the same original table shape and group membership join used by DataCheck.
    string[] gh = ["ItemGroupIdx","ItemID","MinQtty","MaxQtty",..Enumerable.Range(0,16).Select(i=>$"Upgrade{i:D2}"),"CheckSum"];
    string[] gv = ["WeaponGroup","WeaponGroup","1","1","1000",..Enumerable.Repeat("0",15),"1002"];
    string[] dh = ["MapArea","MobId","MinLevel","MaxLevel",..Enumerable.Range(1,45).SelectMany(i=>
        new[]{$"DrItem{i}",$"DrItem{i}R",$"UpGradeMin{i:D2}",$"UpGradeMax{i:D2}",$"Rule{i}",$"Num{i}"})];
    string[] dv = ["-","RespawnFixture","1","60","WeaponGroup","1000","0","0","r","-1",
        ..Enumerable.Range(2,44).SelectMany(_=>new[]{"-","0","0","0","-","0"})];
    string DropText(string name,string[] h,string[] v) => "#TABLE\t"+name+"\n#COLUMNNAME\t"+
        string.Join("\t",h)+"\n#RECORD\t"+string.Join("\t",v)+"\n";
    var serverItems=Table("ItemInfoServer",new[]{Num("ID"),Text(),Col("DropGroupA",9,40),Col("DropGroupB",9,40)},
        new Dictionary<string,object?> {["ID"]=101u,["InxName"]="Item101",["DropGroupA"]="WeaponGroup",["DropGroupB"]="-"} );
    var dropCatalog=MonsterDropCatalog.FromData(equipment,serverItems,DropText("ItemDropGroup",gh,gv),
        DropText("ItemGroup",dh,dv));
    var candidates=dropCatalog.Candidates("RespawnFixture","Map1");
    Check(dropCatalog.GroupCount==1 && dropCatalog.MobRowCount==1 && candidates.Count==1 &&
        candidates[0].Item.Id==101 && candidates[0].Rule.RawRate==1000, "original-style symbolic group joined to item ID");
    Check(MonsterDropCatalog.PlainReward(candidates[0],2)==null &&
        MonsterDropCatalog.PlainReward(candidates[0],1)==new MapItemReward(101,1), "explicit plain loot candidate respects source lot");
    var mismatched=Table("ItemInfoServer",new[]{Num("ID"),Text(),Col("DropGroupA",9,40),Col("DropGroupB",9,40)},
        new Dictionary<string,object?> {["ID"]=101u,["InxName"]="WrongName",["DropGroupA"]="WeaponGroup",["DropGroupB"]="-"} );
    var isolated=MonsterDropCatalog.FromData(equipment,mismatched,DropText("ItemDropGroup",gh,gv),DropText("ItemGroup",dh,dv));
    Check(isolated.NameMismatchIds.SequenceEqual(new ushort[]{101}) && isolated.Candidates("RespawnFixture","Map1").Count==0 &&
        equipment.Find(101)!=null, "mismatched name reported without removing item definition");
    // Exact index takes priority over DropGroupA/B with the same spelling.
    var collision=Table("ItemInfoServer",new[]{Num("ID"),Text(),Col("DropGroupA",9,40),Col("DropGroupB",9,40)},
        new Dictionary<string,object?> {["ID"]=101u,["InxName"]="Item101",["DropGroupA"]="-",["DropGroupB"]="-"},
        new Dictionary<string,object?> {["ID"]=102u,["InxName"]="Item102",["DropGroupA"]="Item101",["DropGroupB"]="-"} );
    var namedCatalog=MonsterDropCatalog.FromData(equipment,collision,DropText("ItemDropGroup",gh,gv),
        DropText("ItemGroup",dh,dv));
    Check(namedCatalog.ResolveItems("Item101").Select(i=>i.Id).SequenceEqual(new ushort[]{101}),
        "original direct item index precedes an identically named membership group");
    string[] stateHeader=[..dh.Take(4),"AbStateCnt",..dh.Skip(4)];
    string[] stateValues=["BreederA",..dv.Skip(1).Take(3),"2",..dv.Skip(4)];
    var stateCatalog=MonsterDropCatalog.FromData(equipment,serverItems,DropText("ItemDropGroup",gh,gv),
        DropText("ItemGroup",stateHeader,stateValues));
    Check(stateCatalog.MatchingRows("RespawnFixture","BreederA",2).Count==1 &&
        stateCatalog.MatchingRows("RespawnFixture","Map1",2).Count==0 &&
        stateCatalog.MatchingRows("RespawnFixture","BreederA",0).Count==0,
        "drop table selection matches breeder group and boss state, not field name");
    var rateRule=candidates[0].Rule;
    Check(MonsterDropCatalog.PassRateGate(rateRule,1,2,999,999) &&
        !MonsterDropCatalog.PassRateGate(rateRule,1,2,999,1000),
        "raw rate uses independent million-scale draw with strict threshold");
    Check(MonsterDropCatalog.PassRateGate(rateRule,7,2,499,999) &&
        !MonsterDropCatalog.PassRateGate(rateRule,7,2,500,0) &&
        !MonsterDropCatalog.PassRateGate(rateRule,12,2,0,0),
        "level difference gate follows original integer threshold");
    Check(MonsterDropCatalog.PassRateGate(rateRule,1,2,999,1499,fieldBonus:1500) &&
        !MonsterDropCatalog.PassRateGate(rateRule,1,2,999,1500,fieldBonus:1500) &&
        !MonsterDropCatalog.PassRateGate(rateRule with {Num=0},1,2,0,0) &&
        !MonsterDropCatalog.PassRateGate(rateRule with {Rule="x"},1,2,0,0),
        "field bonus scales rate and exhausted or non-rate rows do not drop");
    Check(MonsterDropCatalog.PassRateGate(rateRule,1,2,999,199,fieldBonus:-1,chargedBonus:200) &&
        !MonsterDropCatalog.PassRateGate(rateRule,1,2,999,200,fieldBonus:-1,chargedBonus:200) &&
        !MonsterDropCatalog.PassRateGate(rateRule,1,2,0,0,fieldBonus:0),
        "native field bonus clamps before additive bonuses; zero field bonus does not mean neutral");
    var quantityGroup=candidates[0].Group with {MinLot=2,MaxLot=5};
    Check(MonsterDropCatalog.RollQuantity(quantityGroup,0)==2 &&
        MonsterDropCatalog.RollQuantity(quantityGroup,249)==2 &&
        MonsterDropCatalog.RollQuantity(quantityGroup,250)==3 &&
        MonsterDropCatalog.RollQuantity(quantityGroup,999)==5,
        "original thousand-scale quantity calculation includes both bounds");
    string[] finiteRolls=[..dv];
    finiteRolls[9]="1";
    var finiteCatalog=MonsterDropCatalog.FromData(equipment,serverItems,DropText("ItemDropGroup",gh,gv),
        DropText("ItemGroup",dh,finiteRolls));
    Check(finiteCatalog.RollPlain("RespawnFixture",null,1,2,_=>0,_=>true).Rewards
            .SequenceEqual(new[]{new MapItemReward(101,1)}) &&
        finiteCatalog.RollPlain("RespawnFixture",null,1,2,_=>0,_=>true).Rewards.Count==0,
        "finite original drop count is consumed once across separate kills");
    Check(dropCatalog.RollPlain("RespawnFixture",null,1,2,limit=>limit-1,_=>true).Rewards.Count==0 &&
        dropCatalog.RollPlain("RespawnFixture",null,1,2,_=>0,_=>true).Rewards.Count==1 &&
        dropCatalog.RollPlain("RespawnFixture",null,1,2,_=>0,_=>true).Rewards.Count==1,
        "failed probability and unlimited count behave independently of kill count");
    var rejected=dropCatalog.RollPlain("RespawnFixture",null,1,2,_=>0,_=>false);
    Check(rejected.Rewards.Count==0 && rejected.UnsupportedSelections==1,
        "unrepresentable selection is reported rather than silently substituted");
    var chosenReward=MonsterDropCatalog.PlainReward(candidates[0],1)!.Value;

    // A configured item reward, not a reconstruction of NA2016 drop probabilities.
    var lootWorld=new CatalogCombatWorld(id=>MapWithReward(id,chosenReward));
    lootWorld.Register(1);lootWorld.Register(2);
    var lootRoster=new AccountCharacterRoster(root,lootWorld,new JsonCombatCharacterStore(root));
    Check(lootRoster.Create(505,1,0,30,"Loot",1,new(10,0),1000,
        new CharacterAppearance(0,1,0,0,0,0),kit)==Outcome.Ok &&
        lootRoster.Create(606,1,0,31,"Other",1,new(10,0),1000,
        new CharacterAppearance(0,1,0,0,0,0),kit)==Outcome.Ok, "typed loot characters created");
    Check(lootRoster.Connect(505,1,0,30,out var lootRoute)==Outcome.Ok &&
        lootRoster.Connect(606,1,0,31,out _)==Outcome.Ok, "typed loot characters connected");
    var lr=lootRoute!.Value;
    var other=lootWorld.RouteOf(31)!.Value;
    lootRoster.AttackOwned(505,1,lr,1,0);
    var itemKill=lootRoster.AttackOwned(505,1,lr,1,5).Hit ?? throw new Exception("Missing typed kill");
    Check(itemKill.Killed && itemKill.DropId.HasValue && itemKill.ExperienceAwarded==17, "monster kill generates typed reward and XP");
    long itemDrop=itemKill.DropId!.Value;
    Check(lootWorld.Loot(lr,itemDrop,10)==Outcome.Invalid &&
        lootRoster.LootOwnedItem(606,1,lr,itemDrop,10,equipment,4)==Outcome.Missing &&
        lootRoster.LootOwnedItem(606,1,other,itemDrop,10,equipment,4)==Outcome.NotOwner, "typed reward cannot be collected as token or by another owner");
    Check(lootRoster.LootOwnedItem(505,1,lr,itemDrop,0,equipment,4)==Outcome.OutOfRange &&
        lootRoster.LootOwnedItem(505,1,lr,itemDrop,10,equipment,2)==Outcome.Full, "range and full bag preserve reward");
    Check(lootRoster.LootOwnedItem(505,1,lr,itemDrop,10,equipment,4)==Outcome.Ok &&
        lootRoster.CaptureOwnedInventory(505,1,lr)!.Cells.Single(x=>x.ItemId==101).Slot==2 &&
        lootWorld.Capture(lr).State.Progress.Items==0, "picked up item ID and lot, not a token");
    Check(lootRoster.LootOwnedItem(505,1,lr,itemDrop,10,equipment,4)==Outcome.Missing &&
        lootRoster.CaptureOwnedInventory(505,1,lr)!.Cells.Count==4, "duplicate pickup rejected");
    Check(lootRoster.EquipOwnedWeapon(505,1,lr,2,equipment,1)==Outcome.Ok &&
        lootRoster.Transfer(505,1,lr,2,new(10,0),out var lootNext)==Outcome.Ok &&
        lootRoster.Disconnect(505,1,lootNext!.Value)==Outcome.Ok, "looted weapon equipped, transferred and saved");
    var lootRestartWorld=World();
    var lootRestart=new AccountCharacterRoster(root,lootRestartWorld,new JsonCombatCharacterStore(root));
    Check(lootRestart.Connect(505,1,0,32,out var lootRestored)==Outcome.Ok &&
        lootRestart.CaptureOwnedInventory(505,1,lootRestored!.Value)!.Cells.Single(x=>x.Box==8).ItemId==101 &&
        lootRestart.CaptureOwnedInventory(505,1,lootRestored!.Value)!.Cells.Count==4 &&
        lootRestartWorld.Capture(lootRestored!.Value).State.Progress.Experience==17, "looted weapon and experience restored");

}
finally { Directory.Delete(root,true); }
Console.WriteLine($"{count} combat persistence checks passed");
if(count!=90) throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}
sealed class FailingStore(ICombatCharacterStore inner) : ICombatCharacterStore
{
    public CombatCharacterSnapshot? Load(int id)=>inner.Load(id);
    public bool Create(CombatCharacterSnapshot s)=>inner.Create(s);
    public void Save(CombatCharacterSnapshot s)=>throw new IOException("Synthetic disk failure");
}
