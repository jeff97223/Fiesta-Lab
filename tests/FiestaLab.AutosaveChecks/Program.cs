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
CatalogCombatMap Map(int id)
{
    created++;
    var map = new CatalogCombatMap(id,64,mobs,weapons,nav,(_,_,_) => true,
        _ => new PlayerAttackRules(50,5,1000), _ => new(60,300,400,400),
        _ => new(60,150,120), (_,w) => new(300,w.Range,new(3,10,5),new(2,5),1,true,10),500);
    map.Spawn(1,"RespawnFixture",new(0,0));
    return map;
}
CatalogCombatWorld World()
{
    var w=new CatalogCombatWorld(Map);
    w.Register(1); w.Register(2);
    return w;
}
var world=World();
var store=new MemoryStore();
var sessions=new CombatCharacterSessions(world,store);
Check(Reject<ArgumentOutOfRangeException>(()=>new CombatAutosave(world,store,0,1)) &&
    Reject<ArgumentOutOfRangeException>(()=>new CombatAutosave(world,store,1,0)), "invalid schedule rejected");
var auto=new CombatAutosave(world,store,10,2);
foreach(int id in new[]{4,2,3,1})
{
    if(sessions.Create(id,1,new(id==1?10:100,0),1000)!=Outcome.Ok ||
        sessions.Connect(id,(ushort)id)!=Outcome.Ok)throw new Exception("fixture join");
}
Check(auto.Advance().Examined==0 && auto.NextRound==10 && store.Writes.Count==0, "no save before interval");
world.Tick(9);
Check(auto.Advance().Examined==0, "early tick does not save");
world.Tick(10);
var r1=world.RouteOf(1)!.Value;
world.Attack(r1,1,10);
store.FailId=1;
var first=auto.Advance();
Check(first.Examined==2 && first.Saved==1 && first.Pending==2 && first.Failures.SequenceEqual(new[]{new AutosaveFailure(1,"IOException")}), "bounded batch isolates disk failure");
Check(store.Writes.SequenceEqual(new[]{2}) && world.PlayerCount==4, "failure does not remove character or prevent other saves");
Check(auto.Advance().Examined==0 && auto.Pending==2, "same clock cannot bypass budget");
var r3=world.RouteOf(3)!.Value;
Check(world.Transfer(r3,2,3,new(100,0))==Outcome.Ok, "transfer before queued save");
Check(sessions.Disconnect(world.RouteOf(4)!.Value)==Outcome.Ok, "disconnect before queued save");
world.Tick(11);
var second=auto.Advance();
Check(second.Examined==2 && second.Saved==1 && second.Skipped==1 && second.Pending==0, "remaining batch skips disconnected character");
Check(store.Load(3)!.MapId==2 && store.Writes.SequenceEqual(new[]{2,4,3}), "save uses current route not stale route");
Check(auto.NextRound==20, "next interval fixed from round start");
store.FailId=0;
world.Tick(15);
var kill=world.Attack(r1,1,15).Hit ?? throw new Exception("Missing hit");
Check(kill.Killed && world.Loot(r1,kill.DropId!.Value,10)==Outcome.Ok, "progress earned after failed save");
Check(auto.Advance().Examined==0 && store.Load(1)!.Experience==0, "no early retry");
world.Tick(20);
var third=auto.Advance();
Check(third.Saved==2 && third.Failures.Count==0 && third.Pending==1, "failed character retried next round");
Check(store.Load(1)!.Experience==17 && store.Load(1)!.Items==1 && store.Load(1)!.RemainingCooldown==0, "retry saves latest progression and deadline");
world.Tick(21);
Check(auto.Advance().Saved==1 && auto.Pending==0, "round drains");
Check(sessions.Create(5,1,new(100,0),1000)==Outcome.Ok && sessions.Connect(5,5)==Outcome.Ok, "new player between rounds");
world.Tick(1000);
var late=auto.Advance();
Check(late.Examined==2 && late.Pending==2 && auto.NextRound==1010, "late clock starts one round not accumulated catchup");
world.Tick(1001);
Check(auto.Advance().Saved==2 && store.Load(5) is not null && store.Writes.Contains(5), "new player included next round");
var empty=World(); var idle=new CombatAutosave(empty,new MemoryStore(),2,1);
empty.Tick(100);
Check(idle.Advance().Examined==0 && idle.NextRound==102 && idle.Pending==0, "empty world schedules no writes");

var busy=World();var busyStore=new MemoryStore();var bs=new CombatCharacterSessions(busy,busyStore);
foreach(int id in new[]{1,2,3})
{
    bs.Create(id,1,new(100,0),1000);bs.Connect(id,(ushort)id);
}
var slow=new CombatAutosave(busy,busyStore,1,1);
busy.Tick(1);slow.Advance();busy.Tick(2);slow.Advance();busy.Tick(3);
Check(slow.Advance().Saved==1 && busyStore.Writes.SequenceEqual(new[]{1,2,3}), "overdue round drains before starting another");
busy.Tick(4);
Check(slow.Advance().Saved==1 && busyStore.Writes.SequenceEqual(new[]{1,2,3,1}), "next round starts after backlog");
Console.WriteLine($"{count} combat autosave checks passed");
if(count!=22)throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}
sealed class MemoryStore : ICombatCharacterStore
{
    private readonly Dictionary<int,CombatCharacterSnapshot> records=new();
    public List<int> Writes {get;}=new();
    public int FailId {get;set;}
    public CombatCharacterSnapshot? Load(int id)=>records.GetValueOrDefault(id);
    public bool Create(CombatCharacterSnapshot s)=>records.TryAdd(s.CharacterId,s);
    public void Save(CombatCharacterSnapshot s)
    {
        if(s.CharacterId==FailId)throw new IOException("Synthetic failure");
        if(!records.ContainsKey(s.CharacterId))throw new FileNotFoundException();
        records[s.CharacterId]=s;Writes.Add(s.CharacterId);
    }
}
