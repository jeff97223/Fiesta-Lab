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
var nav=new SelectiveNavigation();
CatalogCombatMap Map(int id)=>new(id,64,mobs,weapons,nav,(_,_,_)=>true,
    _=>new PlayerAttackRules(500,5,1000),_=>new(60,300,400,400),
    _=>new(60,150,120),(_,w)=>new(300,w.Range,new(3,10,5),new(2,5),1,true,999),500);
string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".txt");
string txt=string.Join("\n",new[]{
    "#table\tMobRegenGroup",
    "#columnname\tGroupIndex\tIsFamily\tCenterX\tCenterY\tWidth\tHeight\tRangeDegree",
    "#record\tCircle\tN\t100\t100\t0\t0\t20",
    "#record\tFixed\tN\t200\t200\t0\t0\t0",
    "#record\tFamily\tY\t0\t0\t0\t0\t0",
    "#table\tMobRegen",
    "#columnname\tRegenIndex\tMobIndex\tMobNum\tKillNum\tRegStandard\tRegMin\tRegMax\tRegDelta0\tRegSec0",
    "#record\tCircle\tRespawnFixture\t1\t0\t2\t1\t3\t0\t60",
    "#record\tFixed\tRespawnFixture\t1\t0\t2\t1\t3\t0\t60",
    "#record\tFamily\tRespawnFixture\t1\t0\t2\t1\t3\t0\t60"});
try
{
    File.WriteAllText(path,txt);
    var plan=MobRegenPlan.Load(path,mobs,weapons,42,10);
    Check(plan.Slots.Count==2 && plan.DeclaredPopulation==3,"original plan retains unsupported family");
    var first=plan.Slots[0].Position;
    nav.Blocked=p=>p==first || p.X>=180;
    var map=Map(1);
    var r=map.PopulateNavigable(plan,32);
    Check(r.Spawned==1 && map.MobCount==1 && r.Failures.Count==1,"blocked initial draw retried and fixed wall reported");
    var pos=map.Position(10);
    Check(pos!=first && !nav.Blocked(pos),"accepted position is navigable");
    Check((pos.X-100)*(pos.X-100)+(pos.Y-100)*(pos.Y-100)<=21*21,"retry stays in original sampled region");
    Check(r.Failures[0]==new MobSpawnFailure(11,"Fixed","RespawnFixture",32),"failed slot identity and budget preserved");
    Check(r.Spawned+r.Failures.Count+plan.Exclusions.Sum(e=>e.Count)==plan.DeclaredPopulation,"population accounting complete");
    Check(Map(2).PopulateNavigable(plan,32).Spawned==1,"independent map placement");
    var repeated=Map(3);repeated.PopulateNavigable(plan,32);
    Check(repeated.Position(10)==pos,"deterministic accepted draw");
    Check(Reject<ArgumentException>(()=>map.PopulateNavigable(plan)) && map.MobCount==1,"existing ID rejected before mutation");
    Check(Reject<ArgumentOutOfRangeException>(()=>Map(4).PopulateNavigable(plan,0)) &&
        Reject<ArgumentOutOfRangeException>(()=>Map(4).PopulateNavigable(plan,257)),"attempt limit bounded");
    var allBlocked=Map(5);nav.Blocked=_=>true;nav.Calls=0;
    var fail=allBlocked.PopulateNavigable(plan,4);
    Check(fail.Spawned==0 && fail.Failures.Count==2 && nav.Calls==8,"bounded all-blocked search");
    nav.Blocked=_=>false;
    var open=Map(6);var original=open.PopulateNavigable(plan,1);
    Check(original.Spawned==2 && open.Position(10)==first && original.Failures.Count==0,"open terrain preserves first draw");
    nav.Blocked=p=>p.X>=180;
    var strict=Map(7);
    Check(Reject<ArgumentException>(()=>strict.Populate(plan)) && strict.MobCount==0,"strict method preserves rollback");
    // Respawn sequence continues after rejected initial draws, not at the beginning.
    nav.Blocked=p=>p==first || p.X>=180;
    TargetIdentity player=new(1,1);map.Roster.Add(player,pos.X,pos.Y,1000);
    Check(map.Attack(player,10,0).Hit?.AppliedDamage==158 && map.Attack(player,10,5).Hit?.Killed==true,"spawned actor participates in combat");
    map.Roster.Remove(player);
    nav.Blocked=_=>true;
    Check(map.Tick(25).RespawnedMobIds.Count==0 && map.PendingRespawns==1,"blocked respawn deferred");
    nav.Blocked=_=>false;
    Check(map.Tick(26).RespawnedMobIds.SequenceEqual(new[]{10}) && map.Health(10).Hp==200,"deferred respawn accepts later point");
    var next=map.Position(10);
    Check((next.X-100)*(next.X-100)+(next.Y-100)*(next.Y-100)<=21*21,"respawn remains within group sampling");
    nav.Blocked=p=>p.X>=180?throw new InvalidOperationException("test callback"):false;
    var rollback=Map(8);
    Check(Reject<InvalidOperationException>(()=>rollback.PopulateNavigable(plan)) && rollback.MobCount==0,"unexpected failure rolls back added actors");
}
finally{File.Delete(path);}
Console.WriteLine($"{count} navigable population checks passed");
if(count!=18)throw new Exception("Unexpected count");
sealed class SelectiveNavigation:IMobNavigation
{
    public Func<PursuitPoint,bool> Blocked {get;set;}=_=>false;
    public int Calls {get;set;}
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to){Calls++;return !Blocked(to);}
}
