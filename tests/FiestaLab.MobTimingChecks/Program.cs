using FiestaLab.Core;
using FiestaLab.Content;
using FiestaLab.EmuZone;
using Fiesta.Collab.Core.Models;

int count = 0;
void Check(bool ok,string name)
{
    if(!ok) throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name); count++;
}
bool Reject(Action a)
{
    try { a(); return false; } catch(ArgumentException) { return true; }
}
MobAttackDefinition W(int atk=1000,int delay=800,int swing=1000,int hit=300)
    => new(1,"Fixture",0,"-",atk,1000,delay,swing,hit,0,400,400,10,0,0,0,10,0,0,"-",0,0,0);
var w = W();
var t = MobTimingProfiles.ComputeNormalPhysical(w);
Check(t.SwingTenths==10 && t.HitTenths==3 && t.DelayTenths==8 && t.IntervalTenths==18 && t.CastTenths==0,"upstream swing plus delay");
Check(MobTimingProfiles.Create(w)==new MobStrikeTiming(3,18),"actor timing mapping");
Check(MobTimingProfiles.Create(W(600,0,1200,300))==new MobStrikeTiming(3,6),"AtkSpd differs from SwingTime");
Check(MobTimingProfiles.Create(W(1833,467,1833,733))==new MobStrikeTiming(7,22),"truncate each original timing operation");
Check(MobTimingProfiles.Create(W(),500)==new MobStrikeTiming(1,9),"rate scales all three timing components");
Check(MobTimingProfiles.ComputeNormalPhysical(W(0)).SwingTenths==0,"zero AtkSpd handled by upstream");
Check(Reject(()=>MobTimingProfiles.Create(W(0,0,1000,300))),"unrepresentable schedule rejected");
Check(Reject(()=>MobTimingProfiles.Create(W(1000,0,1000,1000))),"hit equal to period rejected explicitly");
Check(Reject(()=>MobTimingProfiles.Create(w with { HitType=1 })) && Reject(()=>MobTimingProfiles.Create(w with { Skill="Spell" })),"magic and skill rows rejected");
Check(Reject(()=>MobTimingProfiles.Create(w with { AttackSpeed=65536 })) && Reject(()=>MobTimingProfiles.Create(w,-1)),"unsupported input bounded");
Check(Reject(()=>MobTimingProfiles.Create(w with { Index=1 })),"no later weapon row fallback");
Check(MobTimingProfiles.CreateMagical(w with {HitType=1})==new MobStrikeTiming(3,18) &&
    Reject(()=>MobTimingProfiles.CreateMagical(w)) &&
    Reject(()=>MobTimingProfiles.CreateMagical(w with {HitType=1,Skill="Spell"})),
    "normal magic shares native timing without accepting physical or skill rows");

TableEntry Table(string name, params Dictionary<string,object?>[] rows) => new()
{
    Schema = new TableSchema { TableName=name,SourceFormat="shn",Columns=[] },Rows=rows
};
Dictionary<string,object?> Info() => new()
{
    ["ID"]=1u,["InxName"]="Fixture",["Level"]=60u,["MaxHP"]=1000u,["IsNPC"]=0u,["Type"]=3u,
    ["WalkSpeed"]=30u,["RunSpeed"]=105u
};
Dictionary<string,object?> Server() => new()
{
    ["ID"]=1u,["InxName"]="Fixture",["Con"]=150u,["AC"]=120u,["MonEXP"]=17u,
    ["EnemyDetectType"]=1u,["DetectCha"]=100u,["CutInterval"]=500u,["CutNonAT"]=20000u,
    ["FollowCha"]=1500u,["WalkChase"]=80u,["ResetInterval"]=0u,["Return2Regen"]=1u,["TurnSpeed"]=100u
};
var mobs=MobCatalog.FromTables(Table("MobInfo",Info()),Table("MobInfoServer",Server()));
var m=mobs.Get("Fixture");
Check(m.WalkSpeed==30 && m.RunSpeed==105 && m.TurnSpeed==100,"raw SHN movement fields preserved");
var i=Info();i.Remove("WalkSpeed");i.Remove("RunSpeed");var s=Server();s.Remove("TurnSpeed");
var legacy=MobCatalog.FromTables(Table("MobInfo",i),Table("MobInfoServer",s)).Get("Fixture");
Check(legacy.WalkSpeed is null && legacy.RunSpeed is null && legacy.TurnSpeed is null,"legacy fixtures explicit unknown speeds");
var sr=Server();sr["TurnSpeed"]=0u;
Check(MobCatalog.FromTables(Table("MobInfo",Info()),Table("MobInfoServer",sr)).Get("Fixture").TurnSpeed==0,"zero preserved distinct from missing");
var weapons=MobWeaponCatalog.FromTable(Table("MobWeapon",new Dictionary<string,object?>
{
    ["ID"]=1u,["InxName"]="Fixture",["Skill"]="-",["AtkSpd"]=1000u,["BlastRate"]=1000u,["AtkDly"]=800u,
    ["SwingTime"]=1000u,["HitTime"]=300u,["AtkType"]=0u,["MinWC"]=400u,["MaxWC"]=400u,["TH"]=10u,
    ["MinMA"]=0u,["MaxMA"]=0u,["MH"]=0u,["Range"]=10u,["MopAttackTarget"]=0u,["HitType"]=0u,
    ["StaName"]="-",["StaStrength"]=0u,["StaRate"]=0u,["AggroInitialize"]=0u
}),mobs);
CatalogCombatMap Map(bool useData) => new(1,64,mobs,weapons,new OpenNavigation(),(_,_,_)=>true,
    _=>new PlayerAttackRules(50,5,1000),_=>new(60,300,400,400),_=>new(60,150,120),
    (_,_)=>new(300,10,new(3,10,5),new(1,5),1),500,useDataAttackTiming:useData);
TargetIdentity p=new(1,1);
var map=Map(true);map.Roster.Add(p,5,0,10000);map.Spawn(1,"Fixture",new(0,0));
MobStrikeEvent Tick(CatalogCombatMap a,int n)=>a.Tick(n).Mobs.Single().Result.Event;
Check(Tick(map,0)==MobStrikeEvent.Started && Tick(map,1)==MobStrikeEvent.None && Tick(map,2)==MobStrikeEvent.None,"data timing delays impact");
Check(Tick(map,3)==MobStrikeEvent.Impact,"impact at three tenths");
Check(Tick(map,17)==MobStrikeEvent.None && Tick(map,18)==MobStrikeEvent.Started && Tick(map,21)==MobStrikeEvent.Impact,"next swing at eighteen tenths");
var old=Map(false);old.Roster.Add(p,5,0,10000);old.Spawn(1,"Fixture",new(0,0));
Check(Tick(old,0)==MobStrikeEvent.Started && Tick(old,1)==MobStrikeEvent.Impact && Tick(old,5)==MobStrikeEvent.Started,"legacy host timing unchanged");
// Bone Slicer action 21 adds to the native neutral rate of 1000.
var boneRate=MobTimingProfiles.ComputeNormalPhysical(w,1300);
Check(boneRate.SwingTenths==13&&boneRate.HitTenths==3&&boneRate.DelayTenths==10&&boneRate.IntervalTenths==23&&
    MobTimingProfiles.Create(w,1350)==new MobStrikeTiming(4,23),
    "original timing calculator uses additive SeverBone rates with integer truncation");
Console.WriteLine($"{count} mob timing checks passed");
if(count!=20) throw new Exception("Unexpected check count");
sealed class OpenNavigation:IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}
