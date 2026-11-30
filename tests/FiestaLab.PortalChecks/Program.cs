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
var nav=new GateNavigation();
bool visible=true;
int level=20;bool party=true;
PortalAccessProfile? Access(int id)=>new(level,party);
CatalogCombatMap Map(int id)
{
    var m=new CatalogCombatMap(id,64,mobs,weapons,nav,(_,_,_)=>visible,
        _=>new PlayerAttackRules(50,5,1000),_=>new(60,300,400,400),
        _=>new(60,150,120),(_,w)=>new(300,w.Range,new(3,10,5),new(2,5),1,true,10),500,
        playerStepBudget:_=>10);
    m.Spawn(1,"RespawnFixture",new(0,0));return m;
}
var world=new CatalogCombatWorld(Map);
world.Register(1);world.Register(2);world.Register(3);
CombatPortal gate=new(10,1,new(10,0),2,new(20,0),5,10,20,true);
world.RegisterPortal(gate);
world.RegisterPortal(new(10,2,new(20,0),1,new(10,0),5,10));
Check(Reject<ArgumentException>(()=>world.RegisterPortal(gate)),"duplicate map-local portal rejected");
Check(Reject<ArgumentException>(()=>world.RegisterPortal(gate with {Id=11,DestinationMapId=99})) &&
    Reject<ArgumentException>(()=>world.RegisterPortal(gate with {Id=11,Radius=0})),"bad portal definition rejected");
world.Join(1,1,1,new(10,0),1000,17,1);
var r=world.RouteOf(1)!.Value;
Check(world.BeginPortal(r,10,Access).Outcome==Outcome.Invalid,"requires running world clock");
world.Tick(0);
Check(world.BeginPortal(r,99,Access).Outcome==Outcome.Missing,"unknown portal rejected");
level=19;
Check(world.BeginPortal(r,10,Access).Outcome==Outcome.Invalid,"level restriction");
level=20;party=false;
Check(world.BeginPortal(r,10,Access).Outcome==Outcome.Invalid,"party restriction");
party=true;
Check(world.BeginPortal(r,10,_=>null).Outcome==Outcome.Invalid,"missing restriction profile fails closed");
visible=false;
Check(world.BeginPortal(r,10,Access).Outcome==Outcome.Blocked,"visibility restriction");
visible=true;
var p=world.BeginPortal(r,10,Access).Prompt!.Value;
Check(p.ExpiresAt==10 && world.LoadedCount==1,"prompt does not load destination");
Check(world.ConfirmPortal(r,p.Id+1,true,Access)==Outcome.Missing,"wrong prompt cannot consume legitimate prompt");
Check(world.ConfirmPortal(r,p.Id,false,Access)==Outcome.Ok && world.RouteOf(1)==r,"decline preserves route");
Check(world.ConfirmPortal(r,p.Id,true,Access)==Outcome.Missing,"declined prompt cannot replay");
p=world.BeginPortal(r,10,Access).Prompt!.Value;
var newer=world.BeginPortal(r,10,Access).Prompt!.Value;
Check(newer.Id!=p.Id && world.ConfirmPortal(r,p.Id,true,Access)==Outcome.Missing,"new prompt invalidates old");
world.Tick(10);
Check(world.ConfirmPortal(r,newer.Id,true,Access)==Outcome.Invalid,"expiry boundary exclusive");
p=world.BeginPortal(r,10,Access).Prompt!.Value;
Check(world.Move(r,new(16,0))==Outcome.Ok && world.ConfirmPortal(r,p.Id,true,Access)==Outcome.OutOfRange,"proximity rechecked after move");
Check(world.BeginPortal(r,10,Access).Outcome==Outcome.OutOfRange,"remote interaction rejected");
world.Tick(11);world.Move(r,new(10,0));
p=world.BeginPortal(r,10,Access).Prompt!.Value;party=false;
Check(world.ConfirmPortal(r,p.Id,true,Access)==Outcome.Invalid,"access rechecked at confirmation");
party=true;nav.BlockArrival=true;
p=world.BeginPortal(r,10,Access).Prompt!.Value;
Check(world.ConfirmPortal(r,p.Id,true,Access)==Outcome.Blocked && world.RouteOf(1)==r && !world.IsLoaded(2),"blocked arrival preserves source");
nav.BlockArrival=false;
world.Join(2,2,1,new(100,0),1000);
p=world.BeginPortal(r,10,Access).Prompt!.Value;
Check(world.ConfirmPortal(r,p.Id,true,Access)==Outcome.Invalid && world.RouteOf(1)==r,"destination handle collision preserves source");
world.Leave(world.RouteOf(2)!.Value);
world.Attack(r,1,11);
var before=world.Capture(r).State;
p=world.BeginPortal(r,10,Access).Prompt!.Value;
Check(world.ConfirmPortal(r,p.Id,true,Access)==Outcome.Ok,"valid confirmation transfers");
var r2=world.RouteOf(1)!.Value;
Check(r2.MapId==2 && r2.Identity.Session!=r.Identity.Session && world.Capture(r2).Position==new PursuitPoint(20,0),"server-defined destination and fresh route");
Check(world.Capture(r2).State==before && world.Attack(r2,1,11).Outcome==Outcome.Cooldown,"progress and attack deadline preserved");
Check(world.ConfirmPortal(r,p.Id,true,Access)==Outcome.Missing,"old route cannot replay");
p=world.BeginPortal(r2,10,_=>null).Prompt!.Value;
Check(world.ConfirmPortal(r2,p.Id,true,_=>null)==Outcome.Ok && world.RouteOf(1)!.Value.MapId==1,"same portal ID local to each map; unrestricted gate");
var r3=world.RouteOf(1)!.Value;
p=world.BeginPortal(r3,10,Access).Prompt!.Value;
world.Leave(r3);world.Join(1,1,1,new(10,0),1000);
Check(world.ConfirmPortal(world.RouteOf(1)!.Value,p.Id,true,Access)==Outcome.Missing,"disconnect clears pending prompt");
var dead=new CatalogCombatWorld(Map);dead.Register(1);dead.Register(2);dead.RegisterPortal(gate);
dead.Join(3,1,3,new(10,0),10);var d=dead.RouteOf(3)!.Value;
dead.Attack(d,1,0);dead.Tick(0);dead.Tick(2);
Check(dead.Capture(d).State.Hp==0 && dead.BeginPortal(d,10,Access).Outcome==Outcome.Missing,"dead character cannot use portal");
Console.WriteLine($"{count} portal checks passed");
if(count!=26)throw new Exception("Unexpected check count");
sealed class GateNavigation : IMobNavigation
{
    public bool BlockArrival {get;set;}
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>!BlockArrival || mapId!=2 || to.X!=20;
}
