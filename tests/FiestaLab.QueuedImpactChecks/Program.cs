using FiestaLab.Core;
using FiestaLab.Content;
using FiestaLab.EmuZone;

int count=0;
void Check(bool ok,string name)
{
    if(!ok) throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name);count++;
}
bool Reject(Action a){try{a();return false;}catch(ArgumentException){return true;}}
TargetIdentity a=new(1,1),b=new(2,1);
var selector=new EmuZoneTargeting();
var nav=new OpenNavigation();
bool Visible(int map,PursuitPoint from,PursuitPoint to)=>true;
MobActor Actor()=>new(1,new(0,0),new(0,100,500,20000),new(1500,30,0,1),new(3,10,5),10,1);
(MapCombatRoster R,MobActor A,MobStrikeActor S,Damage D) Setup(int hit=7,int period=5,int hp=100)
{
    var r=new MapCombatRoster(1);r.Add(a,10,0,hp);r.Add(b,10,0,100);
    var m=Actor();m.ObserveDamage(a,10,1000,0);var d=new Damage();
    return (r,m,new MobStrikeActor(m,new(hit,period),d,MobImpactPolicy.QueuedCommitted),d);
}
MobStrikeTick Tick((MapCombatRoster R,MobActor A,MobStrikeActor S,Damage D) x,int t,bool alive=true)
    => x.S.Tick(x.R,x.R.BuildIndex(64),selector,nav,Visible,0,t,alive);
var x=Setup();
Check(Tick(x,0).Event==MobStrikeEvent.Started && x.S.PendingCount==1 && x.R.Hp(a)==100,"first launch");
x.D.Value=30;
Check(Tick(x,5).Event==MobStrikeEvent.Started && x.S.PendingCount==2 && x.R.Hp(a)==100,"second launch before first lands");
Check(Tick(x,7).AppliedDamage==20 && x.S.PendingCount==1 && x.R.Hp(a)==80,"first due hit captures original damage");
Check(Tick(x,12).Events.Select(e=>e.Event).SequenceEqual(new[]{MobStrikeEvent.Impact,MobStrikeEvent.Started}) && x.R.Hp(a)==50 && x.D.Calls==3,"impact before new launch on same tick");
var block=Setup();block.D.Block=true;Tick(block,0);
block.D.Block=false;block.D.Value=0;Tick(block,5);
var blockedImpact=Tick(block,7);
Check(blockedImpact.ShieldBlocked&&blockedImpact.Events.Single().ShieldBlocked&&
    blockedImpact.AppliedDamage==0&&block.R.Hp(a)==100,"queued shield block survives later miss resolution without HP loss");
var missedImpact=Tick(block,12);
Check(!missedImpact.Events[0].ShieldBlocked&&missedImpact.Events[0].AppliedDamage==0&&
    block.R.Hp(a)==100,"subsequent queued ordinary miss retains distinct result");
var gap=Setup();Tick(gap,0);Tick(gap,5);
var result=Tick(gap,20);
Check(result.Events.Select(e=>e.Event).SequenceEqual(new[]{MobStrikeEvent.Impact,MobStrikeEvent.Impact,MobStrikeEvent.Started}) && gap.R.Hp(a)==60 && gap.D.Calls==3 && gap.S.PendingCount==1,"drain overdue FIFO hits, no catchup launches");
var eq=Setup(5,5);Tick(eq,0);
Check(Tick(eq,5).Events.Select(e=>e.Event).SequenceEqual(new[]{MobStrikeEvent.Impact,MobStrikeEvent.Started}) && eq.S.PendingCount==1,"equal delay and period supported");
var retarget=Setup();Tick(retarget,0);retarget.A.ObserveDamage(b,1000,1000,1);Tick(retarget,5);
Check(Tick(retarget,12).Events.Take(2).Select(e=>e.Victim).SequenceEqual(new[]{a,b}) && retarget.R.Hp(a)==80 && retarget.R.Hp(b)==80,"queued identities independent");
var transfer=Setup();Tick(transfer,0);Tick(transfer,5);
var state=transfer.R.Capture(a);transfer.R.Remove(a);
Check(transfer.R.AcceptTransfer(a,new(10,0),state)==Outcome.Ok,"return on same session");
var cancelled=Tick(transfer,12);
Check(cancelled.Events.Take(2).All(e=>e.Event==MobStrikeEvent.Cancelled) && cancelled.Events.Count==3 && transfer.R.Hp(a)==100,"old admissions cancelled, new admission may launch");
var lethal=Setup(hp:15);Tick(lethal,0);Tick(lethal,5);
var kill=Tick(lethal,12);
Check(kill.Events.Select(e=>e.Event).SequenceEqual(new[]{MobStrikeEvent.Impact,MobStrikeEvent.Cancelled}) && kill.AppliedDamage==15 && lethal.R.Hp(a)==0 && lethal.D.Calls==2,"lethal hit clamps and later hit cancelled");
var dead=Setup();Tick(dead,0);Tick(dead,5);
Check(Tick(dead,6,false).Events.Count==2 && dead.S.PendingCount==0 && dead.R.Hp(a)==100,"attacker death drains all outstanding attacks");
var instant=Setup(0,5);
Check(Tick(instant,0).Events.Count==1 && instant.R.Hp(a)==80 && instant.S.PendingCount==0,"instant hit needs no queue");
Check(Reject(()=>new MobStrikeActor(Actor(),new(65,1),new Damage(),MobImpactPolicy.QueuedCommitted)) &&
      Reject(()=>new MobStrikeActor(Actor(),new(0,0),new Damage(),MobImpactPolicy.QueuedCommitted)) &&
      Reject(()=>new MobStrikeActor(Actor(),new(5,5),new Damage(),MobImpactPolicy.Committed)),"bounded schedule and unchanged legacy rejection");
var cap=Setup(64,1,10000);for(int i=0;i<64;i++)Tick(cap,i);
Check(cap.S.PendingCount==64 && Tick(cap,64).Events.Count==2 && cap.S.PendingCount==64,"capacity boundary exact");
MobAttackDefinition W(int atk,int delay,int swing,int hit)
    =>new(1,"Fixture",0,"-",atk,1000,delay,swing,hit,0,20,20,10,0,0,0,10,0,0,"-",0,0,0);
var cases=new[]{(W(900,1400,4000,2500),25,23),(W(600,0,1166,666),6,5),(W(600,0,1333,700),7,5),(W(1000,0,1700,1400),14,10)};
foreach(var (w,hit,period) in cases)
    Check(MobTimingProfiles.Create(w,allowOverlappingImpacts:true)==new MobStrikeTiming(hit,period) &&
          Reject(()=>MobTimingProfiles.Create(w)),"overlap adapter fixture "+hit+"/"+period);
var map=new MapCombatSimulation(1,64,selector,nav,Visible);
map.Roster.Add(a,10,0,100);
map.AddMob(1,Actor(),new(7,5),new Damage(),impactPolicy:MobImpactPolicy.QueuedCommitted);
map.ObserveDamage(1,a,10,1000,0);
map.Tick(0);map.Tick(5);
Check(map.Tick(12).Mobs.Single().Result.Events.Count==3 && map.Roster.Hp(a)==60,"map exposes all events");
Console.WriteLine($"{count} queued impact checks passed");
if(count!=21)throw new Exception("Unexpected check count");
sealed class Damage:IMobStrikeDamage
{
    public int Value=20;
    public int Calls;
    public bool Block;
    public int Calculate(TargetIdentity victim){Calls++;return Value;}
    public MobStrikeResolution Resolve(TargetIdentity victim)=>new(Block?0:Calculate(victim),Block);
}
sealed class OpenNavigation:IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}
