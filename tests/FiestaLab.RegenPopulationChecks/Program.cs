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
var path = Path.Combine(Path.GetTempPath(),"regen-fixture-"+Guid.NewGuid().ToString("N")+".txt");
string txt = string.Join("\n", new[]{
    "#table\tMobRegenGroup",
    "#columnname\tGroupIndex\tIsFamily\tCenterX\tCenterY\tWidth\tHeight\tRangeDegree",
    "#record\tCircle\tN\t0\t0\t0\t0\t20",
    "#record\tRect\tN\t100\t100\t10\t20\t0",
    "#record\tFamily\tY\t0\t0\t0\t0\t0",
    "#table\tMobRegen",
    "#columnname\tRegenIndex\tMobIndex\tMobNum\tKillNum\tRegStandard\tRegMin\tRegMax\tRegDelta0\tRegSec0",
    "#record\tCircle\tRespawnFixture\t2\t0\t2\t1\t3\t-2\t8",
    "#record\tRect\tRespawnFixture\t3\t0\t4\t3\t5\t0\t60",
    "#record\tFamily\tRespawnFixture\t2\t0\t2\t1\t3\t0\t60",
    "#record\tRect\tUnknownMob\t1\t0\t4\t3\t5\t0\t60"
});
try
{
    File.WriteAllText(path,txt);
    var plan = MobRegenPlan.Load(path,mobs,weapons,42,10);
    Check(plan.Groups.Count==3 && plan.Entries.Count==4 && plan.DeclaredPopulation==8, "two TXT tables and total population");
    Check(plan.Slots.Count==7 && plan.Exclusions.Sum(x=>x.Count)==1, "supported and excluded population accounted for");
    Check(plan.Slots.Where(s=>s.Group.GroupIndex=="Family").Select(s=>s.FamilyLeaderId).SequenceEqual(new int?[]{15,15}), "first family slot becomes breeder leader");
    Check(plan.Exclusions.Any(x=>x.MobName=="UnknownMob" && x.Reason=="Unknown mob"), "unknown mob explicitly excluded");
    Check(plan.Entries[0].Schedule.Single()==(-2,8) && plan.Entries[0].RegMin==1 && plan.Entries[0].RegMax==3, "raw adaptive schedule and bounds preserved");
    Check(plan.Slots.Select(x=>x.Id).SequenceEqual(Enumerable.Range(10,7)), "stable unique local handles");
    Check(plan.Slots.Where(x=>x.Group.GroupIndex=="Circle").All(x=>x.Position.X*x.Position.X+x.Position.Y*x.Position.Y<=21*21 && x.DelayTenths==20), "circle sample and seconds conversion");
    Check(plan.Slots.Where(x=>x.Group.GroupIndex=="Rect").All(x=>x.Position.X is >=80 and <120 && x.Position.Y is >=90 and <110 && x.DelayTenths==40), "rectangle sample uses upstream axis convention");
    Check(plan.Slots.SequenceEqual(MobRegenPlan.Load(path,mobs,weapons,42,10).Slots), "seed reproducibility");
    Check(Reject<InvalidDataException>(()=>MobRegenPlan.Load(path,mobs,weapons,42,10,7)), "declared population cap enforced");
    var a=Map(1); var b=Map(2);
    Check(a.Populate(plan)==7 && b.Populate(plan)==7 && a.GroupIndex(10)=="Circle", "population attached to independent maps");
    Check(Reject<ArgumentException>(()=>a.Populate(plan)) && a.MobCount==7, "collision does not partially spawn");
    TargetIdentity p = new(1,1);
    a.Roster.Add(p,0,0,1000);
    Check(a.Attack(p,10,0).Hit?.AppliedDamage==158 && a.Attack(p,10,5).Hit?.Killed==true && a.PendingRespawns==1, "spawned mob enters combat");
    a.Roster.Remove(p);
    Check(a.Tick(24).RespawnedMobIds.Count==0 && !a.Health(10).Alive, "table standard delay overrides host fixture");
    var due=a.Tick(25);
    var next=a.Position(10);
    Check(due.RespawnedMobIds.SequenceEqual(new[]{10}) && a.Health(10).Hp==200 && next.X*next.X+next.Y*next.Y<=21*21, "respawn resamples original group");
    Check(b.Health(10).Hp==200 && b.PendingRespawns==0 && b.Position(10)==plan.Slots[0].Position, "other map spawn untouched");
    var family=Map(9);family.Populate(plan);
    var familyOther=Map(10);familyOther.Populate(plan);
    var samePoint=family.Position(15);
    Check(samePoint==family.Position(16)&&plan.Slots[5].FamilyLeaderId==15,"family initial position follows leader");
    family.Roster.Add(p,samePoint.X,samePoint.Y,1000);
    Check(family.Attack(p,15,0).Hit?.AppliedDamage==158&&family.MobHate(15).Single().Points==158&&
        family.MobHate(16).Single().Points==39&&family.Health(16).Hp==200,"one quarter threat shared without damage");
    Check(family.MobHate(10).Count==0&&familyOther.MobHate(16).Count==0,"family threat isolated from ordinary group and other maps");
    Check(family.Attack(p,15,5).Hit?.Killed==true&&family.PendingRespawns==0&&family.Health(16).Alive,
        "leader death does not regenerate surviving family");
    family.Attack(p,16,10);
    Check(family.MobHate(16).Single().Points==207,"member receives original hit and previous family threat");
    Check(family.Attack(p,16,15).Hit?.Killed==true&&family.PendingRespawns==1&&family.Roster.Progress(p).Experience==34,
        "last family death schedules one breeder timer and only actual kills grant rewards");
    family.Roster.Remove(p);
    Check(family.Tick(35).RespawnedMobIds.Count==0&&family.PendingRespawns==1,"family uses strict native deadline");
    Check(family.Tick(36).RespawnedMobIds.SequenceEqual(new[]{15,16})&&family.Health(15).Alive&&family.Health(16).Alive&&
        family.Position(15)==family.Position(16)&&family.MobHate(15).Count==0&&family.MobHate(16).Count==0,
        "family respawns together with fresh actors");
    family.Roster.Add(p,samePoint.X,samePoint.Y,1000);
    family.Attack(p,15,37);
    Check(family.MobHate(16).Single().Points==39,"family linkage survives coordinated replacement");
    Check(family.RemoveMob(16)&&family.MobCount==5&&family.PendingRespawns==0,"manual breeder removal removes entire family");
    File.WriteAllText(path,txt.Replace("Family\tRespawnFixture\t2\t0","Family\tRespawnFixture\t2\t1"));
    var threshold=MobRegenPlan.Load(path,mobs,weapons,42,10);
    Check(threshold.Slots.Count==5&&threshold.Exclusions.Any(e=>e.Group=="Family"&&e.Count==2&&e.Reason.Contains("KillNum")),
        "unresolved survivor-termination mode reported without partial family");
    File.WriteAllText(path,txt.Replace("Family\tRespawnFixture\t2","Family\tUnknownMob\t2"));
    var unknownFamily=MobRegenPlan.Load(path,mobs,weapons,42,10);
    Check(unknownFamily.Slots.Count==5&&unknownFamily.Exclusions.Any(e=>e.Group=="Family"&&e.Reason.Contains("incomplete")),
        "unsupported species prevents partial family admission");
    File.WriteAllText(path,txt);
    // Complete original schema; change only file values and instantiate the
    // same compiled loader, population and combat engine.
    string full=txt.Replace("RegDelta0\tRegSec0","RegDelta0\tRegSec0\tRegDelta1\tRegSec1\tRegDelta2\tRegSec2\tRegDelta3\tRegSec3\tRegDelta4");
    full=full.Replace("\t-2\t8\n","\t-1\t2\t0\t4\t0\t6\t1\t8\t2\n")
        .Replace("\t0\t60","\t-1\t2\t0\t4\t0\t6\t1\t8\t2");
    File.WriteAllText(path,full);
    var adaptive=MobRegenPlan.Load(path,mobs,weapons,42,10);
    var schedule=adaptive.Slots[0].Timing??throw new Exception("Missing full native timing");
    Check(schedule.Standard==2&&schedule.Minimum==1&&schedule.Maximum==3&&schedule.Delta0==-1,
        "full native schedule reaches breeder profile from TXT");
    Check(schedule.NextSeconds(2,19)==1&&schedule.NextSeconds(2,20)==2&&schedule.NextSeconds(2,40)==2,
        "short survival bands and strict lower thresholds");
    Check(schedule.NextSeconds(2,60)==2&&schedule.NextSeconds(2,70)==3&&schedule.NextSeconds(1,80)==2&&
        schedule.NextSeconds(1,90)==3,"long survival bands and strict upper thresholds");
    Check(schedule.NextSeconds(1,0)==1&&schedule.NextSeconds(3,90)==3,"bounds applied after each adjustment");
    Check((schedule with {Delta0=-3}).NextSeconds(1,0)==3,"native unsigned underflow clamps to maximum");
    var adaptiveMap=Map(11);adaptiveMap.Populate(adaptive);
    var adaptivePoint=adaptiveMap.Position(10);
    adaptiveMap.Roster.Add(p,adaptivePoint.X,adaptivePoint.Y,1000);
    adaptiveMap.Attack(p,10,0);adaptiveMap.Attack(p,10,5);
    adaptiveMap.Roster.Remove(p);
    Check(adaptiveMap.Tick(15).RespawnedMobIds.Count==0&&adaptiveMap.Tick(16).RespawnedMobIds.SequenceEqual(new[]{10}),
        "fast kill shortens real timer using imported delta and strict deadline");
    adaptivePoint=adaptiveMap.Position(10);
    adaptiveMap.Roster.Add(p,adaptivePoint.X,adaptivePoint.Y,1000);
    adaptiveMap.Attack(p,10,101);adaptiveMap.Attack(p,10,106);
    adaptiveMap.Roster.Remove(p);
    Check(adaptiveMap.Tick(136).RespawnedMobIds.Count==0&&adaptiveMap.Tick(137).RespawnedMobIds.SequenceEqual(new[]{10}),
        "next life adjusts previous delay from actual birth time");
    // Same executable, modified RegDelta0 only; a distinct map must follow
    // the changed file, not the first map's immutable profile.
    File.WriteAllText(path,full.Replace("\t-1\t2\t0\t4","\t0\t2\t0\t4"));
    var revised=MobRegenPlan.Load(path,mobs,weapons,42,10);
    var revisedMap=Map(12);revisedMap.Populate(revised);
    var revisedPoint=revisedMap.Position(10);
    revisedMap.Roster.Add(p,revisedPoint.X,revisedPoint.Y,1000);
    revisedMap.Attack(p,10,0);revisedMap.Attack(p,10,5);
    revisedMap.Roster.Remove(p);
    Check(revisedMap.Tick(16).RespawnedMobIds.Count==0&&revisedMap.Tick(25).RespawnedMobIds.Count==0&&
        revisedMap.Tick(26).RespawnedMobIds.SequenceEqual(new[]{10}),
        "data-only update changes actual respawn without recompiling");
    var familyAdaptive=Map(13);familyAdaptive.Populate(adaptive);
    var familyPoint=familyAdaptive.Position(15);
    familyAdaptive.Roster.Add(p,familyPoint.X,familyPoint.Y,1000);
    familyAdaptive.Attack(p,15,0);familyAdaptive.Attack(p,15,5);
    familyAdaptive.Attack(p,16,100);familyAdaptive.Attack(p,16,105);
    familyAdaptive.Roster.Remove(p);
    Check(familyAdaptive.Tick(115).RespawnedMobIds.Count==0&&
        familyAdaptive.Tick(116).RespawnedMobIds.SequenceEqual(new[]{15,16}),
        "family uses leader survival, schedules only after last death");
    File.WriteAllText(path,txt);
    var blocked=Map(3); nav.BlockRect=true;
    Check(Reject<ArgumentException>(()=>blocked.Populate(plan)) && blocked.MobCount==0, "blocked late spawn rolls back added slots");
    nav.BlockRect=false;
    File.WriteAllText(path,txt.Replace("Circle\tRespawnFixture\t2","Circle\tRespawnFixture\tBAD"));
    Check(Reject<InvalidDataException>(()=>MobRegenPlan.Load(path,mobs,weapons)), "bad numeric text not silently zeroed");
    File.WriteAllText(path,txt.Replace("#record\tCircle\tRespawnFixture","#record\tMissing\tRespawnFixture"));
    Check(Reject<InvalidDataException>(()=>MobRegenPlan.Load(path,mobs,weapons)), "orphan regen row rejected");
    File.WriteAllText(path,txt.Replace("Circle\tN\t0\t0\t0\t0\t20","Circle\tN\t0\t0\t0\t0\t-20"));
    Check(Reject<InvalidDataException>(()=>MobRegenPlan.Load(path,mobs,weapons)), "negative radius rejected");
}
finally { File.Delete(path); }
Console.WriteLine($"{count} regen population checks passed");
if(count!=41) throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool BlockRect {get;set;}
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to) => !BlockRect || to.X<50;
}
