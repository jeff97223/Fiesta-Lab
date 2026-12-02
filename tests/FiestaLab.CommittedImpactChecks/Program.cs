using FiestaLab.Core;
using FiestaLab.EmuZone;

int count=0;
void Check(bool ok,string name)
{
    if(!ok) throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name);count++;
}
TargetIdentity a=new(1,1),b=new(2,1);
var selector=new EmuZoneTargeting();
var nav=new OpenNavigation();
bool Visible(int map,PursuitPoint from,PursuitPoint to)=>true;
bool Hidden(int map,PursuitPoint from,PursuitPoint to)=>false;
MobActor Actor()=>new(1,new(0,0),new(0,100,500,20000),new(1500,30,0,1),new(3,10,5),10,1);
(MapCombatRoster R,MobActor A,MobStrikeActor S,Damage D) Setup(MobImpactPolicy policy=MobImpactPolicy.Committed,int windup=2)
{
    var r=new MapCombatRoster(1);r.Add(a,10,0,100);r.Add(b,10,0,100);
    var m=Actor();m.ObserveDamage(a,10,1000,0);
    var d=new Damage();
    return (r,m,new MobStrikeActor(m,new(windup,5),d,policy),d);
}
MobStrikeTick Tick((MapCombatRoster R,MobActor A,MobStrikeActor S,Damage D) x,int t,bool visible=true,bool alive=true)
    =>x.S.Tick(x.R,x.R.BuildIndex(64),selector,nav,visible?Visible:Hidden,0,t,alive);
var x=Setup();
Check(Tick(x,0).Event==MobStrikeEvent.Started && x.D.Calls==1 && x.R.Hp(a)==100,"resolve damage at launch without applying it");
x.D.Value=80;x.R.Move(a,100,0);
Check(Tick(x,1,false).Event==MobStrikeEvent.None && x.R.Hp(a)==100,"movement and lost visibility do not cancel committed attack");
var landed=Tick(x,2,false);
Check(landed.Event==MobStrikeEvent.Impact && landed.Victim==a && landed.AppliedDamage==20 && x.D.Calls==1 && x.R.Hp(a)==80,"due impact keeps captured damage and victim");
Check(Tick(x,3).Event==MobStrikeEvent.None && x.R.Hp(a)==80,"no repeated impact");
var y=Setup();
Tick(y,0);y.A.ObserveDamage(b,1000,1000,1);
Check(Tick(y,1).Event==MobStrikeEvent.None && Tick(y,2).Victim==a && y.R.Hp(a)==80 && y.R.Hp(b)==100,"aggro switch never redirects committed swing");
var z=Setup();Tick(z,0);z.R.Remove(a);z.R.Add(new(1,2),10,0,100);
Check(Tick(z,2).Event==MobStrikeEvent.Cancelled && z.R.Hp(new(1,2))==100,"replacement session protected");
var transfer=Setup();Tick(transfer,0);var state=transfer.R.Capture(a);transfer.R.Remove(a);
Check(transfer.R.AcceptTransfer(a,new(10,0),state)==Outcome.Ok && Tick(transfer,2).Event==MobStrikeEvent.Cancelled && transfer.R.Hp(a)==100,"same-session departure and return invalidates old map admission");
var dead=Setup();Tick(dead,0);
Check(Tick(dead,2,alive:false).Event==MobStrikeEvent.Cancelled && dead.R.Hp(a)==100,"dead attacker cancels under explicit local policy");
var hidden=Setup();
Check(Tick(hidden,0,visible:false).Event==MobStrikeEvent.None && hidden.D.Calls==0,"visibility still required at launch");
var old=Setup(MobImpactPolicy.Revalidate);Tick(old,0);old.R.Move(a,100,0);
Check(Tick(old,1).Event==MobStrikeEvent.Cancelled && old.D.Calls==0,"legacy cancellation unchanged");
var instant=Setup(windup:0);
Check(Tick(instant,0).AppliedDamage==20 && instant.D.Calls==1,"zero windup resolves once");
var map=new MapCombatSimulation(1,64,selector,nav,Visible);
map.Roster.Add(a,10,0,100);map.AddMob(1,Actor(),new(2,5),new Damage(),impactPolicy:MobImpactPolicy.Committed);
map.ObserveDamage(1,a,10,1000,0);
map.Tick(0);map.Roster.Move(a,100,0);
Check(map.Tick(2).Mobs.Single().Result.AppliedDamage==20 && map.Roster.Hp(a)==80,"map owner propagates committed policy");
var ineligible=Setup();Tick(ineligible,0);ineligible.R.SetEligible(a,false);
Check(Tick(ineligible,2).Event==MobStrikeEvent.Cancelled && ineligible.R.Hp(a)==100,"ineligible target protected");
Console.WriteLine($"{count} committed impact checks passed");
if(count!=13)throw new Exception("Unexpected check count");
sealed class Damage:IMobStrikeDamage
{
    public int Value=20;
    public int Calls;
    public int Calculate(TargetIdentity victim){Calls++;return Value;}
}
sealed class OpenNavigation:IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}
