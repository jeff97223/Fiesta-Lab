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
var world = new CatalogCombatWorld(Map);
for(int i=1;i<=70;i++) world.Register(i);
Check(world.RegisteredCount==70 && world.LoadedCount==0 && created==0, "lazy registration");
Check(Reject<ArgumentException>(()=>world.Register(1)), "duplicate map rejected");
Check(world.Join(1,71,1,new(10,0),1000)==Outcome.Invalid && created==0, "unknown map no load");
Check(world.Join(1,1,1,new(10,0),1000)==Outcome.Ok && world.LoadedCount==1 && world.ActiveMapCount==1, "first join loads one map");
var r1=world.RouteOf(1)!.Value;
Check(world.Join(1,2,1,new(10,0),1000)==Outcome.Invalid && world.LoadedCount==1, "duplicate character cannot join");
Check(world.Attack(r1,1,0).Hit?.AppliedDamage==158 && world.Health(1,1).Hp==42, "routed attack hits local mob");
world.Tick(0); world.Tick(2);
Check(world.Capture(r1).State.Hp==842, "mob retaliation updates routed player");
var kill=world.Attack(r1,1,5).Hit ?? throw new Exception("No kill");
Check(kill.Killed && kill.ExperienceAwarded==17 && world.Loot(r1,kill.DropId!.Value,10)==Outcome.Ok, "XP and loot in routed state");
Check(world.Join(2,2,2,new(100,0),1000)==Outcome.Ok && world.LoadedCount==2, "second map loads independently");
var rOther=world.RouteOf(2)!.Value;
var before=world.Capture(r1);
Check(world.Transfer(r1,2,2,new(10,0))==Outcome.Invalid && world.Capture(r1)==before, "destination handle collision preserves source");
nav.Block=true;
Check(world.Transfer(r1,3,1,new(100,0))==Outcome.Blocked && !world.IsLoaded(3) && world.Capture(r1)==before, "blocked arrival does not publish new map");
nav.Block=false;
Check(world.Transfer(r1,1,1,new(10,0))==Outcome.Invalid && world.Transfer(r1,71,1,new(10,0))==Outcome.Invalid, "invalid transfers rejected");
Check(world.Transfer(r1,2,1,new(10,0))==Outcome.Ok && world.ActiveMapCount==1 && world.PlayerCount==2, "transfer routes to destination");
var r2=world.RouteOf(1)!.Value;
var after=world.Capture(r2);
Check(r2.Identity.Handle==r1.Identity.Handle && r2.Identity.Session!=r1.Identity.Session, "fresh identity generation on transfer");
Check(after.State==before.State && after.Position==new PursuitPoint(10,0) && after.State.Progress==new MapPlayerProgress(17,1), "HP XP inventory and deadline preserved");
Check(world.Attack(r1,1,5).Outcome==Outcome.Missing && !world.Leave(r1) &&
    world.Transfer(r1,3,1,new(10,0))==Outcome.Missing && world.Loot(r1,1,10)==Outcome.Missing, "old route rejected");
Check(Reject<KeyNotFoundException>(()=>world.Capture(r1)), "old route cannot capture character");
Check(world.Attack(r2,1,5).Outcome==Outcome.Cooldown && world.Health(2,1).Hp==200, "transfer cannot bypass cooldown");
var ticks=world.Tick(5);
Check(ticks.Select(t=>t.MapId).SequenceEqual(new[]{1,2}) && ticks.All(t=>t.TimeTenths==5), "one clock and stable loaded map ordering");
Check(world.Tick(6).Single(t=>t.MapId==1).Sleeping, "departed map sleeps");
Check(world.Attack(r2,1,9).Outcome==Outcome.Cooldown && world.Attack(r2,1,10).Hit?.AppliedDamage==158, "absolute cooldown boundary");
Check(world.Attack(rOther,1,9).Outcome==Outcome.Invalid && Reject<ArgumentException>(()=>world.Tick(9)), "global event clock across maps");
Check(world.Transfer(r2,1,1,new(10,0))==Outcome.Ok && world.ActiveMapCount==2, "return to loaded map");
var r3=world.RouteOf(1)!.Value;
Check(r3.Identity.Session>r2.Identity.Session && world.Capture(r3).State.NextAttack==15, "return still gets fresh identity and deadline");
Check(world.Tick(10).Single(t=>t.MapId==2).Mobs.Single().Result.Motion.Decision.Target is null, "departed target no longer selected");
Check(world.Leave(r3) && world.RouteOf(1) is null && !world.Leave(r3), "disconnect removes exact route");
world.Tick(11); world.Tick(12);
var due=world.Tick(15).Single(t=>t.MapId==1);
Check(due.Sleeping && due.RespawnedMobIds.SequenceEqual(new[]{1}) && world.Health(1,1).Hp==200, "empty loaded map respawns under world clock");
Check(world.Join(1,1,1,new(10,0),1000)==Outcome.Ok && world.RouteOf(1)!.Value.Identity.Session>r3.Identity.Session, "new join rejects stale identity");
Check(world.LoadedCount==2 && world.RegisteredCount==70 && world.PlayerCount==2, "only occupied-once maps retained");
Console.WriteLine($"{count} catalogue world checks passed");
if(count!=29) throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool Block {get;set;}
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to) => !Block || to.X<50;
}
