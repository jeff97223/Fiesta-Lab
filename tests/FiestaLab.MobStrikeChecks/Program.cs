using FiestaLab.Core;
using FiestaLab.EmuZone;
using FiestaLab.Content;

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
TargetIdentity a = new(1, 1), b = new(2, 1);
var selector = new EmuZoneTargeting();
var nav = new OpenNavigation();
bool Visible(int map, PursuitPoint from, PursuitPoint to) => true;
bool Hidden(int map, PursuitPoint from, PursuitPoint to) => false;
MobActor Actor(int map = 1) => new(map, new(0, 0), new(0, 100, 500, 20000),
    new(1500, 30, 0, 1), new(3, 10, 5), 10, 1);
var mob = new MobDefinition(0, "FixtureMob", 60, 1000, 1, 2, 5, true);
var weapon = new MobAttackDefinition(0, "FixtureMob", 0, "-", 0, 0, 0, 1000, 500, 0,
    400, 400, 0, 0, 0, 0, 10, 0, 0, "", 0, 0, 0);
var profile = MobPhysicalStrikeProfiles.Create(mob, weapon, 300);
Check(profile == new PhysicalAttackProfile(60, 300, 400, 400), "weapon physical range reaches attack profile");
Check(Reject<ArgumentException>(() => MobPhysicalStrikeProfiles.Create(mob, weapon with { HitType = 1 }, 300)), "magic not silently treated as physical");
Check(Reject<ArgumentException>(() => MobPhysicalStrikeProfiles.Create(mob, weapon with { MinPhysical = 401 }, 300)), "inverted damage rejected");
Check(Reject<ArgumentException>(() => MobPhysicalStrikeProfiles.Create(mob, weapon with { MobId = 3 }, 300)), "wrong mob rejected");
Check(Reject<ArgumentException>(() => MobPhysicalStrikeProfiles.Create(mob, weapon with { Index = 1 }, 300)), "skill index not basic attack");
var calc = new EmuZonePhysicalStrike(profile, id => id == a ? new(60, 150, 120) : new(60, 300, 240), 500);
Check(calc.Calculate(a) == 158 && calc.Calculate(b) == 79, "upstream physical formula on player defence");

var roster = new MapCombatRoster(1);
roster.Add(a, 10, 0, 200); roster.Add(b, 10, 0, 200);
Check(Reject<ArgumentException>(() => roster.Add(new(1, 2), 0, 0, 100)), "duplicate local handle rejected");
var actor = Actor();
actor.ObserveDamage(a, 100, 1000, 0);
var strike = new MobStrikeActor(actor, new(2, 5), calc);
MobStrikeTick T(int t, bool alive = true, bool visible = true) =>
    strike.Tick(roster, roster.BuildIndex(64), selector, nav, visible ? Visible : Hidden, 0, t, alive);
Check(T(0).Event == MobStrikeEvent.Started && roster.Hp(a) == 200, "windup does not apply damage");
Check(T(1).Event == MobStrikeEvent.None && roster.Hp(a) == 200, "no early impact");
Check(T(2).AppliedDamage == 158 && roster.Hp(a) == 42 && roster.Hp(b) == 200, "impact damages only chosen player");
Check(T(3).Event == MobStrikeEvent.None && T(4).Event == MobStrikeEvent.None && roster.Hp(a) == 42, "cooldown enforced");
Check(T(5).Event == MobStrikeEvent.Started, "next windup at period boundary");
Check(T(7).AppliedDamage == 42 && roster.Hp(a) == 0 && roster.Find(a)?.Alive == false, "lethal hit clamps HP and marks death");
Check(T(8).Event == MobStrikeEvent.None && actor.CurrentTarget is null, "dead victim removed from next targeting");
actor.ObserveDamage(b, 100, 1000, 9);
Check(T(9).Event == MobStrikeEvent.None, "new target cannot bypass cooldown");
Check(T(10).Event == MobStrikeEvent.Started, "new target gets windup");
roster.Move(b, 100, 0);
Check(T(11).Event == MobStrikeEvent.Cancelled && roster.Hp(b) == 200, "target leaving range cancels pending strike");
roster.Move(b, 10, 0);
Check(T(12).Event == MobStrikeEvent.None, "cancelled strike still consumes period");
Check(T(15, visible: false).Event == MobStrikeEvent.None, "visibility blocks start");
Check(T(16).Event == MobStrikeEvent.Started && T(17, visible: false).Event == MobStrikeEvent.Cancelled, "visibility loss cancels windup");
Check(T(21).Event == MobStrikeEvent.Started && T(22, alive: false).Event == MobStrikeEvent.Cancelled && roster.Hp(b) == 200, "mob death cancels windup");
Check(Reject<ArgumentException>(() => T(22)), "duplicate tick rejected");

var r2 = new MapCombatRoster(1); r2.Add(a, 10, 0, 500); r2.Add(b, 10, 0, 500);
var m2 = Actor(); m2.ObserveDamage(a, 1, 1000, 0);
var s2 = new MobStrikeActor(m2, new(2, 5), calc);
MobStrikeTick U(int t) => s2.Tick(r2, r2.BuildIndex(64), selector, nav, Visible, 0, t);
Check(U(0).Victim == a, "windup locks identity");
m2.ObserveDamage(b, 100, 1000, 1);
Check(U(1).Event == MobStrikeEvent.Cancelled && r2.Hp(a) == 500 && r2.Hp(b) == 500, "aggro switch does not redirect pending blow");
Check(U(5).Victim == b && U(7).AppliedDamage == 79 && r2.Hp(b) == 421, "new windup attacks new target");
Check(U(10).Event == MobStrikeEvent.Started, "subsequent strike begins");
var stale = r2.BuildIndex(64); r2.Remove(b); r2.Add(new(2, 2), 10, 0, 500);
Check(s2.Tick(r2, stale, selector, nav, Visible, 0, 12).Event == MobStrikeEvent.Cancelled &&
    r2.Hp(new(2, 2)) == 500, "stale snapshot cannot hit replacement session");

var r3 = new MapCombatRoster(1); r3.Add(a, 10, 0, 10);
var shared = r3.BuildIndex(64);
var m3 = Actor(); var m4 = Actor(); m3.ObserveDamage(a, 1, 1000, 0); m4.ObserveDamage(a, 1, 1000, 0);
var s3 = new MobStrikeActor(m3, new(0, 5), calc); var s4 = new MobStrikeActor(m4, new(0, 5), calc);
Check(s3.Tick(r3, shared, selector, nav, Visible, 0, 0).AppliedDamage == 10, "instant impact supported");
Check(s4.Tick(r3, shared, selector, nav, Visible, 0, 0).Event == MobStrikeEvent.None && r3.Hp(a) == 0, "shared stale index cannot strike dead player");
Check(Reject<ArgumentException>(() => s4.Tick(new MapCombatRoster(2), shared, selector, nav, Visible, 0, 1)), "cross-map roster rejected");
Check(Reject<ArgumentException>(() => new MobStrikeActor(Actor(), new(5, 5), calc)), "invalid timing rejected");
// Native timing rates affect new swings, not previously reserved hits.
var dynamicRoster=new MapCombatRoster(1);dynamicRoster.Add(a,10,0,10000);
var dynamicActor=Actor();dynamicActor.ObserveDamage(a,1,1000,0);
var dynamicStrike=new MobStrikeActor(dynamicActor,new(2,5),calc,MobImpactPolicy.Committed);
MobStrikeTick Dynamic(int tick)=>dynamicStrike.Tick(dynamicRoster,dynamicRoster.BuildIndex(64),selector,nav,Visible,0,tick);
Check(Dynamic(0).Event==MobStrikeEvent.Started,"dynamic timing fixture launches normally");
dynamicStrike.SetTiming(new(3,8));
Check(Dynamic(1).Event==MobStrikeEvent.None&&Dynamic(2).Event==MobStrikeEvent.Impact&&
    Dynamic(4).Event==MobStrikeEvent.None&&Dynamic(5).Event==MobStrikeEvent.Started,
    "applying slower timing preserves already committed impact and next launch");
dynamicStrike.SetTiming(new(2,5));
Check(Dynamic(7).Event==MobStrikeEvent.None&&Dynamic(8).Event==MobStrikeEvent.Impact&&
    Dynamic(12).Event==MobStrikeEvent.None&&Dynamic(13).Event==MobStrikeEvent.Started&&
    Dynamic(15).Event==MobStrikeEvent.Impact,
    "expiry preserves the slowed swing deadline and restores following launches");
Check(Reject<ArgumentException>(()=>dynamicStrike.SetTiming(new(5,5)))&&
    Dynamic(18).Event==MobStrikeEvent.Started&&Dynamic(20).Event==MobStrikeEvent.Impact,
    "invalid timing change leaves prior valid schedule intact");
var overlapRoster=new MapCombatRoster(1);overlapRoster.Add(a,10,0,10000);
var overlapActor=Actor();overlapActor.ObserveDamage(a,1,1000,0);
var overlap=new MobStrikeActor(overlapActor,new(8,2),new SequenceDamage(),MobImpactPolicy.QueuedCommitted);
MobStrikeTick Overlap(int tick)=>overlap.Tick(overlapRoster,overlapRoster.BuildIndex(64),selector,nav,Visible,0,tick);
Check(Overlap(0).Events.Single().Event==MobStrikeEvent.Started,"long committed swing queued");
overlap.SetTiming(new(2,2));
Check(Overlap(2).Events.Single().Event==MobStrikeEvent.Started&&
    Overlap(4).Events.Select(e=>e.Event).SequenceEqual(new[]{MobStrikeEvent.Impact,MobStrikeEvent.Started})&&
    Overlap(6).Events.First().AppliedDamage==3,
    "shorter subsequent windup can land before earlier long committed hit");
var equalDue=Overlap(8);
Check(equalDue.Events.Where(e=>e.Event==MobStrikeEvent.Impact).Select(e=>e.AppliedDamage).SequenceEqual(new[]{1,4})&&
    equalDue.Events.Last().Event==MobStrikeEvent.Started,
    "equal deadlines retain original launch order and resolve before new launch");
// Native close-target retreat: reserve at launch, wait for the full
// swing, then run to 80% of the effective attack radius.
var retreatRoster=new MapCombatRoster(1);retreatRoster.Add(a,110,100,10000);
MobActor RetreatActor(Func<int,int> draw,Func<PursuitPoint,PursuitPoint,bool>? line=null)
{
    var m=new MobActor(1,new(100,100),new(0,500,500,20000),new(1500,30,0,1),
        MobStepBudget.NativeSpeeds(40,100),100,1);
    m.ObserveDamage(a,1,1000,0);
    m.ConfigureNativeReposition(draw,line??((_,_)=>true),4);
    return m;
}
int retreatRolls=0;
var retreatActor=RetreatActor(limit=>{retreatRolls++;return 0;});
var retreatStrike=new MobStrikeActor(retreatActor,new(2,6),new SequenceDamage(),MobImpactPolicy.QueuedCommitted);
MobStrikeTick RetreatTick(int t)=>retreatStrike.Tick(retreatRoster,retreatRoster.BuildIndex(64),selector,nav,Visible,0,t);
Check(RetreatTick(0).Event==MobStrikeEvent.Started&&retreatRolls==1&&retreatActor.Position==new PursuitPoint(100,100),
    "normal close swing reserves exactly one native one-in-five draw");
Check(RetreatTick(1).Motion.Position==new PursuitPoint(100,100)&&RetreatTick(2).Event==MobStrikeEvent.Impact&&
    RetreatTick(3).Motion.Position==new PursuitPoint(100,100)&&!retreatActor.HasReposition,
    "retreat waits through hit and full swing without moving prematurely");
var retreatFirst=RetreatTick(4);
Check(retreatFirst.Motion.Decision.Action==PursuitAction.Reposition&&retreatFirst.Motion.Decision.Destination==new PursuitPoint(30,100)&&
    retreatActor.Position==new PursuitPoint(90,100)&&retreatActor.Travel is {Running:true},
    "native radial retreat runs toward eighty percent of effective attack range");
for(int tick=5;tick<=10;tick++)RetreatTick(tick);
Check(retreatActor.Position==new PursuitPoint(30,100)&&retreatActor.Travel is null&&retreatRoster.Hp(a)==9999,
    "retreat completes exact endpoint without extra launches during travel");
Check(RetreatTick(11).Event==MobStrikeEvent.Started&&!retreatActor.HasReposition&&retreatRolls==1,
    "ordinary attack resumes at valid distance without another close roll");
Check(!NativeMobReposition.Eligible(new(100,100),new(125,100),100)&&
    !NativeMobReposition.Eligible(new(100,100),new(250,100),1000)&&
    NativeMobReposition.Eligible(new(100,100),new(249,100),1000),
    "close threshold is strict quarter range capped at 150");
int fallbackRolls=0;
var fallback=NativeMobReposition.Plan(1,new(100,100),new(110,100),100,nav,
    (_,to)=>to.X!=30,limit=>{fallbackRolls++;return 0;});
Check(fallback==new PursuitPoint(110,180)&&fallbackRolls==1,
    "blocked radial retreat uses one native 64-slot random ring fallback");
Check(NativeMobReposition.Plan(1,new(110,100),new(110,100),100,nav,(_,_)=>true,_=>0)==new PursuitPoint(110,180),
    "exact overlap falls back to native ring instead of dividing by zero");
Check(NativeMobReposition.Plan(1,new(100,100),new(110,100),100,nav,(_,_)=>false,_=>0) is null,
    "blocked attack cells reject both retreat and fallback");
var failRetreat=RetreatActor(_=>1);
var failRetreatStrike=new MobStrikeActor(failRetreat,new(2,6),new SequenceDamage(),MobImpactPolicy.QueuedCommitted);
MobStrikeTick FailRetreatTick(int t)=>failRetreatStrike.Tick(retreatRoster,retreatRoster.BuildIndex(64),selector,nav,Visible,0,t);
FailRetreatTick(0);FailRetreatTick(2);
Check(FailRetreatTick(4).Motion.Decision.Action==PursuitAction.AttackInRange&&failRetreat.Position==new PursuitPoint(100,100),
    "four nonzero chance outcomes do not manufacture retreat");
var rootRetreat=RetreatActor(_=>0);
var rootRetreatStrike=new MobStrikeActor(rootRetreat,new(2,6),new SequenceDamage(),MobImpactPolicy.QueuedCommitted);
MobStrikeTick RootRetreatTick(int t)=>rootRetreatStrike.Tick(retreatRoster,retreatRoster.BuildIndex(64),selector,nav,Visible,0,t);
RootRetreatTick(0);rootRetreat.SetAbnormalMoveRate(0);RootRetreatTick(2);
Check(RootRetreatTick(4).Motion.Position==new PursuitPoint(100,100)&&!rootRetreat.HasReposition,
    "movement restriction cancels reserved retreat but preserves committed impact");
var movingRetreat=RetreatActor(_=>0);
var movingRetreatStrike=new MobStrikeActor(movingRetreat,new(2,6),new SequenceDamage(),MobImpactPolicy.QueuedCommitted);
MobStrikeTick MovingRetreatTick(int t)=>movingRetreatStrike.Tick(retreatRoster,retreatRoster.BuildIndex(64),selector,nav,Visible,0,t);
MovingRetreatTick(0);MovingRetreatTick(2);MovingRetreatTick(4);
retreatRoster.Move(a,120,100);
Check(MovingRetreatTick(5).Motion.Decision.Action!=PursuitAction.Reposition&&!movingRetreat.HasReposition,
    "target movement invalidates active retreat and returns to ordinary targeting");
var forceRetreat=RetreatActor(_=>0);
var forceRetreatStrike=new MobStrikeActor(forceRetreat,new(2,6),new SequenceDamage(),MobImpactPolicy.QueuedCommitted);
retreatRoster.Move(a,110,100);
forceRetreatStrike.Tick(retreatRoster,retreatRoster.BuildIndex(64),selector,nav,Visible,0,0);
Check(forceRetreat.BeginReinforcedMovement(new(new(100,100),new(90,100),100,true,0,100))&&
    forceRetreatStrike.Tick(retreatRoster,retreatRoster.BuildIndex(64),selector,nav,Visible,0,1).Motion.Position==new PursuitPoint(90,100)&&
    !forceRetreat.HasReposition,"reinforced movement supersedes ordinary reserved retreat");
// Native ordinary wander. The target is present but neutral until attacked.
var wanderRoster=new MapCombatRoster(1);wanderRoster.Add(a,300,100,10000);
MobActor WanderActor(Func<int,int> draw,Func<PursuitPoint,PursuitPoint,bool>? line=null,int detect=0,int returnCode=1,int rest=0)
{
    var m=new MobActor(1,new(100,100),new(detect,100,500,20000),new(1500,30,0,returnCode),
        MobStepBudget.NativeSpeeds(40,100),100,1);
    m.ConfigureNativeWander(draw,line??((_,_)=>true),rest);
    return m;
}
MobActorTick WanderTick(MobActor m,int tick,bool alive=true)=>m.Tick(wanderRoster.BuildIndex(64),selector,nav,0,tick,alive);
var walkDraws=new List<int>();
var wanderActor=WanderActor(limit=>{walkDraws.Add(limit);return 0;});
Check(WanderTick(wanderActor,0).Decision.Action==PursuitAction.Idle&&
    WanderTick(wanderActor,10).Decision.Action==PursuitAction.Idle&&walkDraws.SequenceEqual(new[]{10}),
    "wander has a strict initial metronome deadline");
var walkStart=WanderTick(wanderActor,11);
Check(walkStart.Decision.Action==PursuitAction.Wander&&walkStart.Decision.Destination==new PursuitPoint(100,130)&&
    walkStart.Position==new PursuitPoint(100,104)&&wanderActor.Travel is {Running:false,Speed:40}&&
    walkDraws.SequenceEqual(new[]{10,100,20,64}),"wander uses native 5 percent draw, 30 unit short walk, exact walk speed");
for(int t=12;t<=18;t++)WanderTick(wanderActor,t);
Check(wanderActor.Position==new PursuitPoint(100,130)&&wanderActor.Travel is null,"wander reaches the exact endpoint rather than weapon radius");
Check(WanderTick(wanderActor,19).Decision.Action==PursuitAction.Idle,"wander does not immediately roll again at arrival");
var noWalk=WanderActor(limit=>limit==100?5:0);
WanderTick(noWalk,0);
Check(WanderTick(noWalk,11).Decision.Action==PursuitAction.Idle&&noWalk.Position==new PursuitPoint(100,100),
    "wander draw 5 is outside the native success interval");
var blockedWalk=WanderActor(_=>0,(_,_)=>false);
WanderTick(blockedWalk,0);
Check(WanderTick(blockedWalk,11).Decision.Action==PursuitAction.Idle&&blockedWalk.Travel is null,
    "wander rejects attack-blocked destinations rather than inventing a route");
var interruptedWalk=WanderActor(_=>0);
WanderTick(interruptedWalk,0);WanderTick(interruptedWalk,11);
interruptedWalk.ObserveDamage(a,10,1000,11);
Check(interruptedWalk.Travel is null&&WanderTick(interruptedWalk,12).Decision.Action==PursuitAction.RunToward,
    "damage interrupts wander and aggro wins");
var rootedWalk=WanderActor(_=>0);
WanderTick(rootedWalk,0);WanderTick(rootedWalk,11);rootedWalk.SetAbnormalMoveRate(0);
Check(WanderTick(rootedWalk,12).Decision.Action==PursuitAction.Idle&&rootedWalk.Travel is null,"root cancels wandering");
var returnWalk=WanderActor(_=>0);
WanderTick(returnWalk,0);WanderTick(returnWalk,11);
for(int t=12;t<=18;t++)WanderTick(returnWalk,t);
Check(WanderTick(returnWalk,551).Decision.Action==PursuitAction.ReturnHome,
    "native 55 second minimum return cycle returns to regen with Return2Regen enabled");
var reanchorWalk=WanderActor(_=>0,returnCode:0,rest:3000);
WanderTick(reanchorWalk,0);WanderTick(reanchorWalk,11);
for(int t=12;t<=18;t++)WanderTick(reanchorWalk,t);
Check(WanderTick(reanchorWalk,551).Decision.Action==PursuitAction.Idle&&reanchorWalk.Position==new PursuitPoint(100,130)&&
    WanderTick(reanchorWalk,581).Decision.Action==PursuitAction.Idle,"Return2Regen disabled keeps the new anchor and observes native rest");
Check(WanderTick(reanchorWalk,582).Decision.Action==PursuitAction.Wander,"wander resumes only after the rest deadline");
var emptyWalk=WanderActor(_=>0);
Check(emptyWalk.Tick(new MapCombatRoster(1).BuildIndex(64),selector,nav,0,0).Decision.Action==PursuitAction.Idle&&
    emptyWalk.Tick(new MapCombatRoster(1).BuildIndex(64),selector,nav,0,600).Decision.Action==PursuitAction.Idle,
    "empty maps do not start wander catchup");
Check(Reject<ArgumentException>(()=>WanderActor(_=>0,detect:2)),"NoBrain cannot be configured for random wander");
// Roaming counts attempts, not seconds. Each step uses the full configured distance.
MobActor RoamActor(int number=2,int distance=8,int rest=3000,int returnCode=1,Func<PursuitPoint,PursuitPoint,bool>? line=null,Func<int,int>? draw=null)
{
    var m=new MobActor(1,new(100,100),new(0,100,500,20000),new(1500,30,0,returnCode),
        MobStepBudget.NativeSpeeds(40,100),100,1);
    m.ConfigureNativeRoaming(draw??(_=>0),line??((_,_)=>true),number,distance,rest);
    return m;
}
var roamDraws=new List<int>();
var roam=RoamActor(draw:limit=>{roamDraws.Add(limit);return 0;});
Check(WanderTick(roam,0).Decision.Action==PursuitAction.Wander&&roam.Position==new PursuitPoint(100,104)&&
    roam.Travel is {Running:false,Speed:40}&&roamDraws.SequenceEqual(new[]{64}),"roaming starts without ordinary wander lottery");
Check(WanderTick(roam,1).Position==new PursuitPoint(100,108)&&roam.Travel is null&&roamDraws.Count==1,
    "roaming finishes one leg before reserving another");
Check(WanderTick(roam,2).Decision.Destination==new PursuitPoint(100,116)&&
    WanderTick(roam,3).Position==new PursuitPoint(100,116)&&roamDraws.Count==2,"roaming uses original distance for both attempts");
Check(WanderTick(roam,4).Decision.Action==PursuitAction.ReturnHome&&roam.Position==new PursuitPoint(100,106)&&
    roam.Travel is {Running:true,Speed:100},"roaming returns after the configured count");
Check(WanderTick(roam,5).Position==new PursuitPoint(100,100)&&
    WanderTick(roam,6).Decision.Action==PursuitAction.Idle&&WanderTick(roam,36).Decision.Action==PursuitAction.Idle,
    "roaming rest begins at completion, not return launch");
Check(WanderTick(roam,37).Decision.Action==PursuitAction.Wander&&roamDraws.Count==3,"roaming resumes strictly after the rest deadline");
var anchoredRoam=RoamActor(number:1,returnCode:0);
WanderTick(anchoredRoam,0);WanderTick(anchoredRoam,1);
Check(WanderTick(anchoredRoam,2).Decision.Action==PursuitAction.Idle&&anchoredRoam.Position==new PursuitPoint(100,108)&&
    WanderTick(anchoredRoam,32).Decision.Action==PursuitAction.Idle&&
    WanderTick(anchoredRoam,33).Decision.Destination==new PursuitPoint(100,116),"roaming reanchors without returning when Return2Regen is zero");
int failedRoamDraws=0;
var failedRoam=RoamActor(line:(_,_)=>false,draw:_=>{failedRoamDraws++;return 0;});
Check(WanderTick(failedRoam,0).Decision.Action==PursuitAction.Idle&&WanderTick(failedRoam,1).Decision.Action==PursuitAction.Idle&&
    WanderTick(failedRoam,2).Decision.Action==PursuitAction.Idle&&WanderTick(failedRoam,32).Decision.Action==PursuitAction.Idle&&
    failedRoamDraws==2,"failed roaming destinations consume attempts and then rest");
var zeroRoam=RoamActor(number:0,draw:_=>throw new Exception("zero roaming count must not draw"));
Check(WanderTick(zeroRoam,0).Decision.Action==PursuitAction.Idle&&WanderTick(zeroRoam,100).Decision.Action==PursuitAction.Idle,
    "zero roaming count does not walk away from regen");
var rootedRoam=RoamActor();WanderTick(rootedRoam,0);rootedRoam.SetAbnormalMoveRate(0);
Check(WanderTick(rootedRoam,1).Decision.Action==PursuitAction.Idle&&rootedRoam.Travel is null,
    "root interrupts roaming");
var attackedRoam=RoamActor();WanderTick(attackedRoam,0);attackedRoam.ObserveDamage(a,10,1000,0);
Check(attackedRoam.Travel is null&&WanderTick(attackedRoam,1).Decision.Action==PursuitAction.RunToward,
    "aggro interrupts roaming");
Check(Reject<ArgumentException>(()=>RoamActor(number:128))&&Reject<ArgumentException>(()=>RoamActor(distance:65536)),
    "roaming rejects values outside native bit widths");
// Named paths are independent of random roaming; sentinel coordinates never enter the world.
var routePoints=new[]{new PursuitPoint(100,100),new PursuitPoint(100,130),new PursuitPoint(100,160)};
var pingRoute=new NativeMobRoute(routePoints,false);
var loopRoute=new NativeMobRoute(routePoints,true);
MobActor PatrolActor(NativeMobRoute route,Func<PursuitPoint,PursuitPoint,bool>? line=null,int detect=0)
{
    var m=new MobActor(1,route.Spawn,new(detect,100,500,20000),new(1500,30,0,1),
        MobStepBudget.NativeSpeeds(40,100),100,1);
    m.ConfigureNativePatrol(route,line??((_,_)=>true),3000);
    return m;
}
var ping=PatrolActor(pingRoute);
Check(WanderTick(ping,0).Decision.Destination==routePoints[1]&&ping.Position==new PursuitPoint(100,104)&&
    ping.Travel is {Running:false,Speed:40},"patrol starts from node zero toward node one");
for(int i=1;i<=7;i++)WanderTick(ping,i);
Check(ping.Position==routePoints[1]&&ping.Travel is null&&WanderTick(ping,8).Decision.Action==PursuitAction.Idle&&
    WanderTick(ping,58).Decision.Action==PursuitAction.Idle,"patrol rests five seconds at reached node");
Check(WanderTick(ping,59).Decision.Destination==routePoints[2],"patrol advances after waypoint rest");
for(int i=60;i<=66;i++)WanderTick(ping,i);
WanderTick(ping,67);WanderTick(ping,117);
Check(WanderTick(ping,118).Decision.Destination==routePoints[1],"return reverses direction, not a jump to zero sentinel");
for(int i=119;i<=125;i++)WanderTick(ping,i);
WanderTick(ping,126);
Check(WanderTick(ping,177).Decision.Destination==routePoints[0],"return traverses first waypoint in reverse");
for(int i=178;i<=184;i++)WanderTick(ping,i);
WanderTick(ping,185);
Check(WanderTick(ping,236).Decision.Destination==routePoints[1],"return reverses again at first node");
var loop=PatrolActor(loopRoute);
for(int i=0;i<=8;i++)WanderTick(loop,i);
for(int i=59;i<=67;i++)WanderTick(loop,i);
Check(WanderTick(loop,118).Decision.Destination==routePoints[0],"rotate resumes at first waypoint");
var blockedPatrol=PatrolActor(pingRoute,(_,_)=>false);
Check(WanderTick(blockedPatrol,0).Decision.Action==PursuitAction.Idle&&blockedPatrol.Position==routePoints[0]&&
    WanderTick(blockedPatrol,100).Decision.Action==PursuitAction.Idle,"blocked patrol does not skip waypoint or teleport");
var rootedPatrol=PatrolActor(pingRoute);
WanderTick(rootedPatrol,0);rootedPatrol.SetAbnormalMoveRate(0);
Check(WanderTick(rootedPatrol,1).Decision.Action==PursuitAction.Idle&&rootedPatrol.Travel is null,"root cancels patrol travel");
rootedPatrol.SetAbnormalMoveRate(1000);
Check(WanderTick(rootedPatrol,2).Decision.Destination==routePoints[1],"patrol cursor survives root");
var attackedPatrol=PatrolActor(pingRoute);
WanderTick(attackedPatrol,0);attackedPatrol.ObserveDamage(a,10,1000,0);
Check(attackedPatrol.Travel is null&&WanderTick(attackedPatrol,1).Decision.Action==PursuitAction.RunToward,
    "patrol yields to aggro");
Check(WanderTick(PatrolActor(pingRoute),0).Decision.Destination==routePoints[1]&&
    Reject<ArgumentException>(()=>PatrolActor(pingRoute,detect:2)),"new incarnation resets cursor; NoBrain cannot patrol");
var routeDirectory=Directory.CreateTempSubdirectory("FiestaLab-Roaming-");
try
{
    string txt=Path.Combine(routeDirectory.FullName,"FixtureGroup.txt");
    string prefix="#table\tRoaming\n#columntype\tWORD\tDWRD\tDWRD\tSTRING[32]\n#columnname\tID\tX\tY\tEventIndex\n";
    string body="#record\t0\t100\t100\t-\n#record\t1\t100\t130\t-\n";
    File.WriteAllText(txt,prefix+body+"#record\t2\t0\t0\trotate\n#end\n");
    var source=new MobRoamSource(routeDirectory.FullName);
    Check(source.Find("fixturegroup") is {} parsed&&parsed.Rotate&&parsed.Points.SequenceEqual(routePoints.Take(2))&&
        source.Find("FixtureMob")==null,"Roaming TXT binds group name and strips terminal record");
    File.WriteAllText(txt,prefix+body+"#record\t2\t0\t0\treturn\n#end\n");
    Check(source.Find("FixtureGroup") is {Rotate:false},"return terminal parsed independently");
    File.WriteAllText(txt,prefix+body+"#record\t3\t0\t0\treturn\n#end\n");
    Check(Reject<InvalidDataException>(()=>source.Find("FixtureGroup")),"non-sequential route records rejected");
    File.WriteAllText(txt,prefix+body+"#record\t2\t0\t0\tunknown\n#end\n");
    Check(Reject<InvalidDataException>(()=>source.Find("FixtureGroup")),"unsupported event rejected rather than traversed");
}
finally {routeDirectory.Delete(true);}
Console.WriteLine($"{count} mob strike checks passed");
if (count != 92) throw new Exception("Unexpected check count");

sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}

sealed class SequenceDamage:IMobStrikeDamage
{
    private int count;
    public int Calculate(TargetIdentity victim)=>++count;
}
