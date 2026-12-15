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
CatalogCombatMap Map(int id) => new(id,64,mobs,weapons,nav,(_,_,_) => true,
    _ => new PlayerAttackRules(500,5,1000), _ => new(60,300,400,400),
    _ => new(60,150,120), (_,w) => new(300,w.Range,new(3,10,5),new(2,5),1,true,999),500);
string root=Path.Combine(Path.GetTempPath(),"field-pop-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string fieldPath=Path.Combine(root,"Field.txt");
    string regenFolder=Path.Combine(root,"MobRegen");Directory.CreateDirectory(regenFolder);
    var mapInfo=new[]{"A","B","C","D","E"}.Select((x,i)=>new MapInfoEntry(i,x,x,x)).ToArray();
    string Row(string name,int serial,string from="-",string to="-",int kq=0)
    {
        var a=Enumerable.Repeat("0",53).ToArray();
        a[0]=name;a[1]=from;a[2]=to;a[3]=serial.ToString();a[4]=name;a[5]=kq.ToString();
        a[6]="256";a[7]="256";a[9]="-";a[23]=name;a[33]="";a[49]="";a[51]="";
        return "#Record\t"+string.Join("\t",a);
    }
    File.WriteAllText(fieldPath,string.Join("\n",new[]{
        "#Table\tFieldList","#ColumnName\t"+FieldCatalog.FieldColumns,
        Row("A",0),Row("B",1),Row("C",2),Row("D",3,"00","09",1),Row("E",4),
        "#Table\tGuildTournamentMap","#ColumnName\tName",
        "#Table\tInstanceDungeon","#ColumnName\tName",
        "#Table\tTutorialMap","#ColumnName\tName","#End"}));
    var fields=FieldCatalog.Load(fieldPath,mapInfo);
    string group="#table\tMobRegenGroup\n#columnname\t\tGroupIndex\tIsFamily\tCenterX\tCenterY\tWidth\tHeight\tRangeDegree\t\t";
    string entries="#table\tMobRegen\n#columnname\t\tRegenIndex\tMobIndex\tMobNum\tKillNum\tRegStandard\tRegMin\tRegMax\tRegDelta0\tRegSec0\tRegDelta1\t\t";
    string full=group+"\n#record\t\tG\tN\t0\t0\t0\t0\t0\t\t\n"+entries+
        "\n#record\t\tG\tRespawnFixture\t3\t0\t5\t1\t7\t-3\t15\t2\t\t";
    string empty=group+"\n;#record\t\tInactive\tN\t0\t0\t0\t0\t0\n"+entries;
    File.WriteAllText(Path.Combine(regenFolder,"a.TXT"),full);
    File.WriteAllText(Path.Combine(regenFolder,"B.txt"),empty);
    File.WriteAllText(Path.Combine(regenFolder,"D.txt"),full);
    File.WriteAllText(Path.Combine(regenFolder,"E.txt"),"bad data");
    File.WriteAllText(Path.Combine(regenFolder,"Other.txt"),full);
    File.WriteAllText(Path.Combine(regenFolder,"C.bak"),full);
    Directory.CreateDirectory(Path.Combine(regenFolder,"Instant"));
    File.WriteAllText(Path.Combine(regenFolder,"Instant","C.txt"),full);
    var source=new FieldPopulationSource(regenFolder,fields,mobs,weapons);
    Check(source.Bindings.Count==4 && source.AvailableCount==3,"ordinary fields and explicit top-level file inventory");
    Check(source.Bindings.Single(b=>b.Field.ClientMap=="A").Filename=="a.TXT","case-insensitive filename binding");
    Check(source.Bindings.Single(b=>b.Field.ClientMap=="C").Filename is null,"missing file not replaced by instance or backup");
    Check(source.UnboundFiles.SequenceEqual(new[]{"D.txt","Other.txt"}),"layered and orphan files retained separately");
    Check(Reject<FileNotFoundException>(()=>source.LoadPlan(3)) && Reject<KeyNotFoundException>(()=>source.LoadPlan(4)),"missing and unsupported fields rejected");
    var plan=source.LoadPlan(1,42);
    Check(plan.DeclaredPopulation==3 && plan.Slots.Count==3 && plan.Slots.All(s=>s.DelayTenths==50),"original-style padded records parsed");
    Check(plan.Entries.Single().Schedule.SequenceEqual(new[]{(-3,15),(2,0)}),"final delta retained without guessing seconds");
    Check(plan.Slots.SequenceEqual(source.LoadPlan(1,42).Slots),"repeatable map-seeded plan");
    Check(source.LoadPlan(2).DeclaredPopulation==0 && source.LoadPlan(2).Slots.Count==0,"explicit empty file distinguished from missing");
    Check(Reject<InvalidDataException>(()=>source.LoadPlan(5)),"malformed file rejected on demand");
    Check(Reject<InvalidDataException>(()=>source.LoadPlan(1,maxPopulation:2)),"population cap kept");
    int factoryCalls=0;
    var portals=new FieldPortalPlan([new CombatPortal(1,1,new(10,0),2,new(0,0),5,10),
        new CombatPortal(2,1,new(10,0),3,new(0,0),5,10)],[new FieldGateExclusion(99,"Earlier exclusion")]);
    var assembly=source.CreateWorld(f=>{factoryCalls++;return Map(f.RuntimeId);},portals);
    var world=assembly.World;
    Check(world.RegisteredCount==3 && world.LoadedCount==0 && factoryCalls==0,"registration does not load populations");
    Check(assembly.Exclusions.Count==2 && assembly.Exclusions.Any(e=>e.RowId==2),"portal to missing field excluded and prior exclusions kept");
    Check(Reject<InvalidDataException>(()=>world.Join(10,5,1,new(0,0),1000)) && world.LoadedCount==0 && factoryCalls==0,"invalid file cannot publish a map");
    Check(world.Join(1,1,1,new(10,0),1000)==Outcome.Ok && world.LoadedCount==1 && factoryCalls==1,"first player loads only requested population");
    Check(world.Health(1,1).Hp==200 && world.Health(1,3).Hp==200,"declared supported mobs instantiated");
    Check(world.Join(2,1,2,new(20,0),1000)==Outcome.Ok && factoryCalls==1,"second player reuses existing population");
    world.Tick(0);
    var route=world.RouteOf(1)!.Value;
    Check(world.BeginPortal(route,2,_=>null).Outcome==Outcome.Missing,"omitted portal not exposed");
    var prompt=world.BeginPortal(route,1,_=>null).Prompt!.Value;
    Check(world.ConfirmPortal(route,prompt.Id,true,_=>null)==Outcome.Ok &&
        world.RouteOf(1)!.Value.MapId==2 && world.LoadedCount==2 && factoryCalls==2,"valid gate lazily loads empty destination");
    // One continuous offline scenario: empty starter, populated destination, combat and reload.
    var twoWay=new FieldPortalPlan([new CombatPortal(3,2,new(0,0),1,new(10,0),5,10),
        new CombatPortal(4,1,new(10,0),2,new(0,0),5,10),portals.Portals[1]],[]);
    var reports=new Dictionary<int,(MobRegenPlan Plan,NavigablePopulationResult Result)>();
    FieldWorldAssembly Scenario()=>source.CreateNavigableWorld(f=>Map(f.RuntimeId),twoWay,[1,2],
        (field,p,result)=>reports[field.RuntimeId]=(p,result));
    Check(Reject<ArgumentException>(()=>source.CreateNavigableWorld(f=>Map(f.RuntimeId),twoWay,[1,3],(_,_,_)=>{})),
        "scenario rejects fields without explicit data");
    Check(Reject<ArgumentException>(()=>source.CreateNavigableWorld(f=>Map(f.RuntimeId),twoWay,[1,1],(_,_,_)=>{})),
        "scenario rejects duplicate field selection");
    var scenario=Scenario(); var sw=scenario.World;
    Check(sw.RegisteredCount==2 && sw.LoadedCount==0 && reports.Count==0 && scenario.Exclusions.Count==1,
        "selected fields remain lazy; out-of-scenario portal reported");
    var store=new JsonCombatCharacterStore(Path.Combine(root,"scenario-save"));
    var sessions=new CombatCharacterSessions(sw,store);
    Check(sessions.Create(50,2,new(0,0),1000)==Outcome.Ok && sessions.Connect(50,20)==Outcome.Ok &&
        reports[2].Result.Spawned==0 && sw.LoadedCount==1,"start in explicit empty field");
    sw.Tick(0);
    var initial=sw.RouteOf(50)!.Value;
    var enter=sw.BeginPortal(initial,3,_=>null);
    Check(enter.Outcome==Outcome.Ok && sw.ConfirmPortal(initial,enter.Prompt!.Value.Id,true,_=>null)==Outcome.Ok,
        "ordinary gate connects starter to populated field");
    var combat=sw.RouteOf(50)!.Value;
    var report=reports[1];
    Check(combat.MapId==1 && sw.LoadedCount==2 && report.Result.Spawned==3 &&
        report.Result.Failures.Count==0 && report.Plan.DeclaredPopulation==3,"destination population accounted");
    var firstHit=sw.Attack(combat,1,0);
    sw.Tick(1);
    var kill=sw.Attack(combat,1,5).Hit ?? throw new Exception("Missing scenario kill");
    Check(firstHit.Hit?.AppliedDamage==158 && kill.Killed && kill.DropId.HasValue,"two attacks kill a loaded monster");
    Check(sw.Loot(combat,kill.DropId!.Value,20)==Outcome.Ok &&
        sw.Capture(combat).State.Progress==new MapPlayerProgress(17,1),"reward collected by character");
    sw.Tick(5);
    var back=sw.BeginPortal(combat,4,_=>null);
    Check(back.Outcome==Outcome.Ok && sw.ConfirmPortal(combat,back.Prompt!.Value.Id,true,_=>null)==Outcome.Ok,
        "return gate preserves combat state");
    var returnRoute=sw.RouteOf(50)!.Value;
    Check(sessions.Disconnect(returnRoute)==Outcome.Ok && sw.PlayerCount==0 &&
        store.Load(50) is {MapId:2,Experience:17,Items:1},"save after returning from combat");
    reports.Clear();
    var restarted=Scenario().World;
    var resumed=new CombatCharacterSessions(restarted,new JsonCombatCharacterStore(Path.Combine(root,"scenario-save")));
    Check(resumed.Connect(50,21)==Outcome.Ok && restarted.LoadedCount==1 && reports.ContainsKey(2),
        "reconnect reloads saved map only");
    var restored=restarted.RouteOf(50)!.Value;
    Check(restarted.Capture(restored).State.Progress==new MapPlayerProgress(17,1) &&
        resumed.Connect(50,22)==Outcome.Invalid && resumed.Disconnect(restored)==Outcome.Ok,
        "progress retained without duplicated character");
    File.WriteAllText(Path.Combine(regenFolder,"A.txt"),full);
    if(Directory.EnumerateFiles(regenFolder).Count(x=>Path.GetFileName(x).Equals("a.txt",StringComparison.OrdinalIgnoreCase))==2)
        Check(Reject<InvalidDataException>(()=>new FieldPopulationSource(regenFolder,fields,mobs,weapons)),"ambiguous case aliases rejected");
    else Check(true,"case-insensitive filesystem has no duplicate aliases");

}
finally{Directory.Delete(root,true);}
Console.WriteLine($"{count} field population checks passed");
if(count!=32)throw new Exception("Unexpected count");
if(args.Length==2 && args[0]=="--roumen")
{
    // Data integration only. No sockets, no client, no authentication provider.
    string shine=args[1];
    var itemCatalog=await InventoryItemCatalog.LoadAsync(shine);
    var dropCatalog=await MonsterDropCatalog.LoadAsync(shine,itemCatalog);
    var defaults=CharacterCreationCatalog.Parse(File.ReadAllText(Path.Combine(shine,"DefaultCharacterData.txt")));
    var starter=await CharacterStarterCatalog.LoadAsync(defaults,Path.Combine(shine,"ItemInfo.shn"));
    var kit=starter.Find(1) ?? throw new InvalidDataException("Missing fighter starter kit");
    var rm=await MobCatalog.LoadAsync(shine);
    if(File.Exists(Path.Combine(shine,"MobKillAble.shn")))
    {
        var slime=rm.Get("Slime");
        if(slime.MobKillIndex is null||slime.KillPermission is not {User:true})
            throw new InvalidDataException("Original Slime lacks player kill permission");
        Console.WriteLine("Original MobKillAble resolved ordinary Slime user permission");
    }
    var rw=await MobWeaponCatalog.LoadAsync(shine,rm);
    var npc=await NpcPortalCatalog.LoadAsync(Path.Combine(shine,"MapInfo.shn"),Path.Combine(shine,"World","NPC.txt"));
    var fc=FieldCatalog.Load(Path.Combine(shine,"World","Field.txt"),npc.Maps);
    int town=fc.ResolveOrdinary("RouN") ?? throw new InvalidDataException("Missing starter");
    int forest=fc.ResolveOrdinary("RouCos01") ?? throw new InvalidDataException("Missing adjacent field");
    var rs=new FieldPopulationSource(Path.Combine(shine,"MobRegen"),fc,rm,rw);
    var gates=fc.PlanPortals(npc,100,30);
    var outbound=gates.Portals.Single(p=>p.Id==npc.Gates.Single(g=>g.Npc.Map=="RouN" && g.Npc.Argument=="GateRou2").Npc.RowId);
    var inbound=gates.Portals.Single(p=>p.Id==npc.Gates.Single(g=>g.Npc.Map=="RouCos01" && g.Npc.Argument=="GateRouCos011").Npc.RowId);
    Check(outbound.SourceMapId==town && outbound.DestinationMapId==forest &&
        inbound.SourceMapId==forest && inbound.DestinationMapId==town,"original bidirectional gate bindings");
    var loaded=new Dictionary<int,CatalogCombatMap>();
    var results=new Dictionary<int,NavigablePopulationResult>();
    var geometry=new Dictionary<int,EmuZoneBlockNavigation>();
    foreach(var field in fc.Ordinary.Where(f=>f.RuntimeId==town || f.RuntimeId==forest))
        geometry.Add(field.RuntimeId,EmuZoneBlockNavigation.Load(field.RuntimeId,
            Path.Combine(shine,"BlockInfo",field.ClientMap+".shbd")));
    var rewards=new Dictionary<string,MapItemReward?>(StringComparer.OrdinalIgnoreCase);
    MapItemReward? Reward(MobDefinition mob)
    {
        if(rewards.TryGetValue(mob.Name,out var existing)) return existing;
        var candidate=dropCatalog.Candidates(mob.Name,"RouCos01")
            .Select(c=>MonsterDropCatalog.PlainReward(c,c.Group.MinLot))
            .FirstOrDefault(r=>r.HasValue);
        rewards.Add(mob.Name,candidate);
        return candidate;
    }
    FieldWorldAssembly Prepare()=>rs.CreateNavigableWorld(field=>
    {
        int id=field.RuntimeId;
        var grid=geometry[id];
        // Local provisional fixture rules, not a reconstruction of original combat.
        var map=new CatalogCombatMap(id,64,rm,rw,grid,grid.CanTraverse,
            _=>new PlayerAttackRules(10000,5,1000),_=>new(60,300,20000,20000),
            _=>new(60,150,120),(mob,w)=>new MobRuntimeRules(300,w.Range,new(3,10,5),new(2,5),1,false,999)
                {ItemDrop=Reward(mob)},500,playerStepBudget:_=>10000);
        loaded[id]=map;return map;
    },gates,[town,forest],(field,p,result)=>
    {
        int excluded=p.Exclusions.Sum(e=>e.Count);
        Check(result.Spawned+result.Failures.Count+excluded==p.DeclaredPopulation,"complete accounting "+field.ClientMap);
        Console.WriteLine($"REAL {field.ClientMap}: declared={p.DeclaredPopulation} spawned={result.Spawned} excluded={excluded} blocked={result.Failures.Count}");
        foreach(var failure in result.Failures)
            Console.WriteLine($"Unplaced: {failure.Id} {failure.GroupIndex} {failure.MobName}");
        results[field.RuntimeId]=result;
    });
    var w=Prepare().World;
    string save=Path.Combine(Path.GetTempPath(),"roumen-items-"+Guid.NewGuid().ToString("N"));
    try
    {
    var roster=new AccountCharacterRoster(save,w,new JsonCombatCharacterStore(save));
    Check(w.RegisteredCount==2 && w.LoadedCount==0,"real scenario maps registered lazily");
    // Begin at original gate. Large HP, damage/range and movement budget are fixture values only.
    Check(roster.Create(101,1,0,1,"RoumenTest",town,outbound.Source,100000,
        new CharacterAppearance(0,1,0,0,0,0),kit)==Outcome.Ok &&
        roster.Connect(101,1,0,1,out _)==Outcome.Ok,"real gate point admits offline test character with original starter items");
    w.Tick(0);
    var tr=w.RouteOf(1)!.Value;
    var request=w.BeginPortal(tr,outbound.Id,_=>new PortalAccessProfile(1,false));
    Check(request.Outcome==Outcome.Ok && w.ConfirmPortal(tr,request.Prompt!.Value.Id,true,_=>new PortalAccessProfile(1,false))==Outcome.Ok,
        "real portal transfers to original arrival");
    var fr=w.RouteOf(1)!.Value;
    Check(fr.MapId==forest && w.Capture(fr).Position==outbound.Arrival && w.LoadedCount==2 &&
        results[town].Spawned==0 && results[forest].Spawned>0 &&
        loaded[forest].MobCount==results[forest].Spawned,"real forest is populated on entry");
    var target=roster.CaptureOwnedVisibleMobs(101,1,fr,10000)!
        .Where(m=>Reward(loaded[forest].Definition(m.RuntimeId)).HasValue &&
            geometry[forest].CanTraverse(forest,outbound.Arrival,m.Position))
        .OrderBy(m=>Math.Pow((long)m.Position.X-outbound.Arrival.X,2)+Math.Pow((long)m.Position.Y-outbound.Arrival.Y,2))
        .FirstOrDefault();
    Check(target.RuntimeId>0,"reachable populated monster with resolved original item candidate");
    var definition=loaded[forest].Definition(target.RuntimeId);
    var expected=Reward(definition)!.Value;
    PlayerHitResult? kill=null;
    int clock=0;
    for(int n=0;n<10;n++,clock+=5)
    {
        var attack=roster.AttackOwned(101,1,fr,target.RuntimeId,clock);
        if(attack.Hit is {Killed:true} hit){kill=hit;break;}
        if(attack.Outcome!=Outcome.Ok) throw new InvalidOperationException("Scenario attack: "+attack.Outcome);
    }
    Check(kill.HasValue && kill.Value.ExperienceAwarded==definition.Experience && kill.Value.DropId.HasValue,
        "original monster awards original XP and selected item");
    long dropId=kill!.Value.DropId!.Value;
    Check(loaded[forest].FindDrop(dropId)?.Item==expected,"ground drop contains resolved item ID and lot");
    var before=roster.CaptureOwnedInventory(101,1,fr)!.Cells.Count;
    Check(roster.LootOwnedItem(101,1,fr,dropId,10000,itemCatalog,128)==Outcome.Ok &&
        roster.LootOwnedItem(101,1,fr,dropId,10000,itemCatalog,128)==Outcome.Missing &&
        roster.CaptureOwnedInventory(101,1,fr)!.Cells.Count==before+1,
        "item collected once into actual starter inventory");
    var collected=roster.CaptureOwnedInventory(101,1,fr)!.Cells;
    var path=new EmuZonePathNavigation(geometry[forest],maxExpanded:4096)
        .FindPath(forest,w.Capture(fr).Position,inbound.Source) ?? throw new InvalidDataException("Return gate route unavailable");
    foreach(var point in path)
    {
        w.Tick(++clock);
        if(w.Capture(fr).Position!=point)
            Check(roster.MoveOwned(101,1,fr,point)==Outcome.Ok,"walk return path segment");
    }
    w.Tick(++clock);
    var back=roster.BeginOwnedPortal(101,1,fr,inbound.Id,_=>new PortalAccessProfile(1,false));
    Check(back.Outcome==Outcome.Ok && roster.ConfirmOwnedPortal(101,1,fr,back.Prompt!.Value.Id,true,
        _=>new PortalAccessProfile(1,false),out var returned)==Outcome.Ok,
        "original return portal works after collection");
    var savedRoute=w.RouteOf(1)!.Value;
    Check(savedRoute.MapId==town && roster.Disconnect(101,1,savedRoute)==Outcome.Ok && w.PlayerCount==0,
        "save original item and XP after return");
    var restarted=Prepare().World;
    var restoredRoster=new AccountCharacterRoster(save,restarted,new JsonCombatCharacterStore(save));
    Check(restoredRoster.Connect(101,1,0,2,out var restored)==Outcome.Ok &&
        restarted.LoadedCount==1 && restarted.Capture(restored!.Value).State.Progress.Experience==definition.Experience &&
        restoredRoster.CaptureOwnedInventory(101,1,restored!.Value)!.Cells.SequenceEqual(collected),
        "reconnect original town with exact item cells and XP");
    Console.WriteLine($"ORIGINAL ITEM SCENARIO: {definition.Name}, XP {definition.Experience}, item {expected.ItemId}, lot {expected.Lot}, inventory {before}->{collected.Count}");
    }
    finally { Directory.Delete(save,true); }
    Console.WriteLine("Original-data field and item integration complete; deterministic fixture reward and combat, no client validation.");
}
else if(args.Length==1)
{
    string shine=args[0];
    var realMobs=await MobCatalog.LoadAsync(shine);
    var realWeapons=await MobWeaponCatalog.LoadAsync(shine,realMobs);
    var npc=await NpcPortalCatalog.LoadAsync(Path.Combine(shine,"MapInfo.shn"),Path.Combine(shine,"World","NPC.txt"));
    var fc=FieldCatalog.Load(Path.Combine(shine,"World","Field.txt"),npc.Maps);
    var rs=new FieldPopulationSource(Path.Combine(shine,"MobRegen"),fc,realMobs,realWeapons);
    Console.WriteLine($"REAL available={rs.AvailableCount} ordinary={rs.Bindings.Count}");
    foreach(var b in rs.Bindings.Where(b=>b.Filename is not null))
    {
        var p=rs.LoadPlan(b.Field.RuntimeId);
        Console.WriteLine($"{p.MapName}: declared={p.DeclaredPopulation} included={p.Slots.Count} excluded={p.Exclusions.Sum(e=>e.Count)}");
    }
}
else if(args.Length!=0)throw new ArgumentException("Supply Shine folder or no arguments");
sealed class ToggleNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}
