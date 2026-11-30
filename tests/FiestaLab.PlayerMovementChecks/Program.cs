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
var nav=new ToggleNavigation();
int? step=5;
CatalogCombatMap Map(int id)
{
    var m=new CatalogCombatMap(id,64,mobs,weapons,nav,(_,_,_)=>true,
        _=>new PlayerAttackRules(50,5,1000),_=>new(60,300,400,400),
        _=>new(60,150,120),(_,w)=>new(300,w.Range,new(3,10,5),new(2,5),1,true,10),500,
        playerStepBudget:_=>step);
    m.Spawn(1,"RespawnFixture",new(0,0));
    return m;
}
var world=new CatalogCombatWorld(Map);world.Register(1);world.Register(2);
world.Join(1,1,1,new(10,0),1000);world.Join(2,1,2,new(100,0),1000);
var r=world.RouteOf(1)!.Value;var q=world.RouteOf(2)!.Value;
Check(world.Move(r,new(13,4))==Outcome.Invalid, "no move before first world tick");
world.Tick(0);
Check(world.Move(new(99,1,new(99,1)),new(0,0))==Outcome.Missing, "unknown route rejected");
Check(world.Move(r,new(1000001,0))==Outcome.Blocked, "coordinate bounds");
Check(world.Move(r,new(10,0))==Outcome.Invalid, "zero step rejected");
Check(world.Move(r,new(14,4))==Outcome.OutOfRange && world.Capture(r).Position==new PursuitPoint(10,0), "diagonal distance Euclidean");
step=null;
Check(world.Move(r,new(13,4))==Outcome.Invalid, "missing server speed profile");
step=-1;
Check(Reject<InvalidOperationException>(()=>world.Move(r,new(13,4))), "bad host movement policy rejected");
step=5;
Check(world.Move(r,new(13,4))==Outcome.Ok && world.Capture(r).Position==new PursuitPoint(13,4), "exact 3-4-5 distance accepted");
Check(world.Move(r,new(14,4))==Outcome.Cooldown, "one accepted step per tick");
Check(world.Move(q,new(105,0))==Outcome.Ok, "independent character budgets");
world.Tick(1);nav.Wall=true;
Check(world.Move(r,new(16,4))==Outcome.Blocked && world.Capture(r).Position==new PursuitPoint(13,4), "whole segment crossing wall rejected");
Check(world.Move(r,new(14,4))==Outcome.Ok, "failed move does not consume allowance");
Check(world.Transfer(r,2,1,new(10,0))==Outcome.Ok, "trusted transfer");
var r2=world.RouteOf(1)!.Value;
Check(world.Move(r,new(10,0))==Outcome.Missing && world.Move(r2,new(11,0))==Outcome.Cooldown, "transfer cannot grant extra step");
world.Tick(2);nav.Wall=false;
Check(world.Move(r2,new(15,0))==Outcome.Ok, "new tick permits move on new map");
world.Tick(100);
Check(world.Move(r2,new(25,0))==Outcome.OutOfRange && world.Move(r2,new(20,0))==Outcome.Ok, "missed ticks do not bank movement");
Check(world.Attack(r2,1,101).Hit?.AppliedDamage==158, "attack uses current position");
Check(world.Move(r2,new(21,0))==Outcome.Invalid, "no movement behind future accepted event");
world.Tick(101);
Check(world.Move(r2,new(21,0))==Outcome.Ok, "world catches up to event");
var snapshot=world.Capture(r2);
Check(snapshot.Position==new PursuitPoint(21,0) && snapshot.State.NextAttack==106, "movement preserves combat deadline");
world.Leave(r2);
Check(world.Move(r2,new(22,0))==Outcome.Missing, "disconnected route rejected");
var dead=new CatalogCombatWorld(Map);dead.Register(1);dead.Join(3,1,3,new(10,0),10);
var dr=dead.RouteOf(3)!.Value;
dead.Attack(dr,1,0);dead.Tick(0);dead.Tick(2);
Check(dead.Capture(dr).State.Hp==0 && dead.Move(dr,new(11,0))==Outcome.Missing, "dead character cannot move");
var combat=new CatalogCombatWorld(Map);combat.Register(1);combat.Join(4,1,4,new(10,0),1000);
var cr=combat.RouteOf(4)!.Value;
combat.Attack(cr,1,0);combat.Tick(0);
Check(combat.Move(cr,new(15,0))==Outcome.Ok, "move after monster windup");
Check(combat.Tick(2).Single().Mobs.Single().Result.Event==MobStrikeEvent.Cancelled &&
    combat.Capture(cr).State.Hp==1000, "next combat tick sees moved position");
Console.WriteLine($"{count} player movement checks passed");
if(count!=24)throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool Wall {get;set;}
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to) =>
        !Wall || !((from.X<15 && to.X>=15)||(from.X>=15 && to.X<15));
}
