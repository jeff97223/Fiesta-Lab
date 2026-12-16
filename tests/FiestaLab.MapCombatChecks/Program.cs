using FiestaLab.Core;
using FiestaLab.EmuZone;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
bool Reject(Action action)
{
    try { action(); return false; }
    catch (ArgumentException) { return true; }
}
var selector = new EmuZoneTargeting();
var nav = new OpenNavigation();
MapCombatSimulation Map(int id) => new(id, 64, selector, nav, (_, _, _) => true);
MobActor Actor(int map, int policy = 0) => new(map, new(0, 0), new(policy, 100, 500, 20000),
    new(1500, 30, 0, 1), new(3, 10, 5), 10, 1);
var damage = new ConstantDamage(25);
TargetIdentity a = new(1, 1), b = new(1, 2);
var m = Map(1); var other = Map(2);
Check(m.Tick(0).IndexBuilds == 0 && m.MobCount == 0, "empty actor registry skips index");
m.Roster.Add(a, 10, 0, 20); other.Roster.Add(a, 10, 0, 100);
var first = Actor(1); var second = Actor(1);
m.AddMob(20, second, new(0, 5), damage);
m.AddMob(10, first, new(0, 5), damage);
Check(m.MobCount == 2 && Reject(() => m.AddMob(30, first, new(0, 5), damage)), "duplicate actor rejected");
Check(Reject(() => m.AddMob(20, Actor(1), new(0, 5), damage)), "duplicate mob ID rejected");
Check(Reject(() => m.AddMob(30, Actor(2), new(0, 5), damage)), "wrong map actor rejected");
Check(Reject(() => m.SetFacing(10, 180)), "invalid orientation rejected");
Check(Reject(() => m.ObserveDamage(10, b, 10, 1000, 1)), "absent attacker cannot add threat");
m.ObserveDamage(20, a, 10, 1000, 1); m.ObserveDamage(10, a, 10, 1000, 1);
Check(Reject(() => m.Tick(0)), "old or duplicate map tick rejected");
var t = m.Tick(1);
Check(t.IndexBuilds == 1 && t.IndexedPlayers == 1 && t.Mobs.Count == 2, "one shared snapshot for multiple mobs");
Check(t.Mobs.Select(x => x.MobId).SequenceEqual(new[]{10,20}), "deterministic mob processing order");
Check(t.Mobs[0].Result.AppliedDamage == 20 && t.Mobs[1].Result.AppliedDamage == 0 && m.Roster.Hp(a) == 0,
    "later actor cannot hit a player killed earlier in the same tick");
Check(other.Roster.Hp(a) == 100 && other.Tick(1).IndexBuilds == 0, "separate map and clock isolation");
Check(Reject(() => m.ObserveDamage(20, a, 10, 1000, 2)), "dead attacker rejected");
m.Roster.Remove(a); m.Roster.Add(b, 10, 0, 100);
var next = m.Tick(2);
Check(next.Mobs.All(x => x.Result.AppliedDamage == 0) && m.Roster.Hp(b) == 100, "new session does not inherit old threat");
Check(m.RemoveMob(10) && !m.RemoveMob(10) && m.MobCount == 1, "removed actor not scheduled");
m.ObserveDamage(20, b, 10, 1000, 3);
Check(Reject(() => m.Tick(2)), "tick cannot precede accepted input");
Check(m.Tick(3).Mobs.Single().Result.AppliedDamage == 25 && m.Roster.Hp(b) == 75, "actor that never started a strike is ready for new target");
Check(m.Tick(6).Mobs.Single().Result.AppliedDamage == 0 && m.Roster.Hp(b) == 75, "cooldown follows actual strike start");
m.Roster.Remove(b);
var empty = m.Tick(7);
Check(empty.IndexBuilds == 1 && empty.IndexedPlayers == 0 && empty.Mobs.Count == 1, "empty player list still processes actor state");
Check(m.RemoveMob(20) && m.Tick(8).IndexBuilds == 0, "last actor removal stops snapshot work");
// Native HP order is per target, shared by target-info, misses, hits and DOT.
var ordered=Map(3);
ordered.Roster.Add(a,100,0,1000);
TargetIdentity secondCaster=new(2,1);
ordered.Roster.Add(secondCaster,120,0,1000);
ordered.AddMob(1,Actor(3),new(0,5),new ConstantDamage(0),maxHp:100);
ordered.AddMob(2,Actor(3),new(0,5),new ConstantDamage(0),maxHp:100);
Check(ordered.ReserveTargetHpOrder(1)==1&&ordered.ReserveTargetHpOrder(1)==2&&
    ordered.ReserveTargetHpOrder(2)==1&&ordered.ReserveTargetHpOrder(999)==null,
    "target observations allocate separate orders per monster");
var orderedMiss=ordered.ResolvePlayerSkillImpact(a,1,0,1000,()=>0);
var orderedHit=ordered.ApplyPlayerHit(1,secondCaster,10,1000,0);
var orderedDot=ordered.ApplyNonlethalPeriodicDamage(1,a,55,11,0);
Check(orderedMiss.Hit is {Missed:true,HpOrder:3}&&orderedHit.HpOrder==4&&
    orderedDot is {HpOrder:5,AppliedDamage:11,Health:{Hp:79}}&&ordered.ReserveTargetHpOrder(2)==2,
    "miss, other caster hit and DOT share one authoritative target order");
Check(ordered.ApplyNonlethalPeriodicDamage(999,a,55,11,0)==null&&ordered.ReserveTargetHpOrder(1)==6,
    "invalid periodic target has no order side effect");
var orderedKill=ordered.ApplyPlayerHit(1,a,100,1000,0);
ordered.ReplaceDeadMob(1,Actor(3),new(0,5),new ConstantDamage(0));
Check(orderedKill.HpOrder==7&&ordered.ReserveTargetHpOrder(1)==1&&ordered.Health(1).Hp==100,
    "fresh spawn generation has independent order");
for(int i=1;i<ushort.MaxValue;i++)ordered.ReserveTargetHpOrder(1);
Check(ordered.ReserveTargetHpOrder(1)==0&&ordered.ReserveTargetHpOrder(1)==1,
    "native WORD order wraps through zero");
// Zone.c sasa_GetDamage (11125–11143) and sasa_Routine (12677–12688):
// action 27 cannot remove the last HP; zero damage emits no impact.
var floor=Map(4);
floor.Roster.Add(a,100,0,1000);
int rewardRolls=0;
floor.AddMob(1,Actor(4),new(0,5),new ConstantDamage(0),maxHp:12,
    reward:new MapMobReward(30,false){RollItems=_=>{rewardRolls++;return new[]{new MapItemReward(1,1)};}});
var floorFirst=floor.ApplyNonlethalPeriodicDamage(1,a,55,8,0);
Check(floorFirst is {AppliedDamage:8,HpOrder:1,Health:{Hp:4}}&&
    floor.Roster.Progress(a).Experience==0&&rewardRolls==0,
    "periodic damage before the floor never grants XP or rolls loot");
floor.Roster.Remove(a);
floor.Roster.Add(b,100,0,1000);
var floorSecond=floor.ApplyNonlethalPeriodicDamage(1,a,51,11,1);
Check(floorSecond is {AppliedDamage:3,HpOrder:2,Health:{Hp:1}}&&
    floor.Health(1).Alive&&floor.Roster.Progress(b).Experience==0&&rewardRolls==0,
    "old caster generation may leave; another DOT clamps to one HP without reward");
Check(floor.ApplyNonlethalPeriodicDamage(1,a,55,11,1)==null&&
    floor.ApplyNonlethalPeriodicDamage(1,b,51,11,1)==null&&
    floor.ReserveTargetHpOrder(1)==3&&rewardRolls==0,
    "periodic pulses at one HP do not allocate orders or roll rewards");
var floorKill=floor.ApplyPlayerHit(1,b,1,1000,2);
Check(floorKill is {Killed:true,HpOrder:4,ExperienceAwarded:30,DropId:not null}&&
    floor.Roster.Progress(b).Experience==30&&rewardRolls==1,
    "only the subsequent lethal strike awards XP and rolls loot once");
var lethalMap=Map(5);
lethalMap.Roster.Add(a,100,0,1000);
lethalMap.AddMob(1,Actor(5),new(0,5),new ConstantDamage(0),maxHp:12,
    reward:new MapMobReward(30,false){Item=new MapItemReward(1,1)});
var lethalPulse=lethalMap.ApplyPeriodicDamage(1,a,55,100,1,0);
Check(lethalPulse is {AppliedDamage:12,Health:{Hp:0},ExperienceAwarded:30,DropId:not null}&&
    lethalMap.Roster.Progress(a).Experience==30&&lethalMap.ApplyPeriodicDamage(1,a,55,0,1,1)==null,
    "action 67 removes last HP and grants the caster reward only once");
lethalMap.Roster.Remove(a);
lethalMap.Roster.Add(b,100,0,1000);
lethalMap.AddMob(2,Actor(5),new(0,5),new ConstantDamage(0),maxHp:1,
    reward:new MapMobReward(30,false){Item=new MapItemReward(1,1)});
Check(lethalMap.ApplyPeriodicDamage(2,a,55,0,1,2) is {Health:{Hp:0},ExperienceAwarded:0,DropId:null}&&
    lethalMap.Roster.Progress(b).Experience==0,"stale lethal DOT cannot reward replacement incarnation");
// Field launch is one map-owned reservation; the impact selects current live mobs.
var field=Map(6);
field.Roster.Add(a,100,100,1000);
MobActor FieldActor(int x,int y)=>new(6,new(x,y),new(0,100,500,20000),
    new(1500,30,0,1),new(3,10,5),10,1);
foreach(var (id,x,y) in new[]{(10,210,200),(2,200,210),(3,200,200),(4,250,200),
    (5,251,200),(6,202,200),(7,203,200)})
    field.AddMob(id,FieldActor(x,y),new(0,5),new ConstantDamage(0),maxHp:100);
field.ApplyPlayerHit(6,a,100,1000,0);
bool? OpenField(PursuitPoint from,PursuitPoint to)=>true;
var center=new PursuitPoint(200,200);
Check(field.CheckPlayerFieldSkill(a,center,0,141,OpenField)==Outcome.OutOfRange&&
    field.CheckPlayerFieldSkill(a,center,0,142,(_,_)=>null)==Outcome.Invalid&&
    field.CheckPlayerFieldSkill(a,center,0,142,(_,_)=>false)==Outcome.Blocked&&
    field.CheckPlayerFieldSkill(b,center,0,142,OpenField)==Outcome.Missing&&
    field.CheckPlayerFieldSkill(a,new(-1,200),0,142,OpenField)==Outcome.Invalid,
    "field admission rejects range, unknown/blocked attack line, stale caster and invalid XY");
Check(field.ReservePlayerFieldSkill(a,center,0,142,3,OpenField)==Outcome.Ok&&
    field.ReservePlayerFieldSkill(a,center,1,142,3,OpenField)==Outcome.Cooldown&&
    field.Health(3).Hp==100,"field launch reserves one swing without HP change");
Check(field.SelectPlayerFieldTargets(a,center,1,50,3,id=>id!=7)!.SequenceEqual(new[]{3,2,10})&&
    field.SelectPlayerFieldTargets(a,center,1,50,255,id=>id!=7)!.SequenceEqual(new[]{3,2,10,4})&&
    field.SelectPlayerFieldTargets(a,center,1,50,0,_=>true)==null,
    "field selection filters dead and ineligible mobs, includes radius boundary, sorts and caps");
field.RemoveMob(3);
field.AddMob(8,FieldActor(200,200),new(0,5),new ConstantDamage(0),maxHp:100);
var fieldTargets=field.SelectPlayerFieldTargets(a,center,2,50,2,id=>id!=7)!;
var fieldImpacts=fieldTargets.Select(id=>field.ResolvePlayerSkillImpact(a,id,2,1000,()=>12)).ToArray();
Check(fieldTargets.SequenceEqual(new[]{8,2})&&fieldImpacts.All(x=>x.Hit is {AppliedDamage:12,HpOrder:1})&&
    field.Health(10).Hp==100,"impact sees newly present targets and reuses independent HP orders without per-target swing");
Check(field.SelectPlayerFieldTargets(a,new(900,900),2,5,10,_=>true) is {Count:0}&&
    field.SelectPlayerFieldTargets(b,center,2,50,10,_=>true)==null&&
    field.CheckPlayerFieldSkill(a,center,3,142,OpenField)==Outcome.Ok,
    "valid empty field is distinct from missing caster; swing deadline unchanged by multiple impacts");
// A restricted monster remains targetable; committed hits retain their
// existing deadline, but no fresh attack is launched until release.
var stunned=Map(7);
stunned.Roster.Add(a,10,0,1000);
stunned.AddMob(1,Actor(7),new(2,5),new ConstantDamage(25),maxHp:100,impactPolicy:MobImpactPolicy.QueuedCommitted);
stunned.ObserveDamage(1,a,10,1000,0);
Check(stunned.Tick(0).Mobs.Single().Result.Event==MobStrikeEvent.Started&&
    stunned.SetMobAttackRestricted(1,true),
    "stun may follow an already launched queued attack");
Check(stunned.Tick(2).Mobs.Single().Result.AppliedDamage==25&&
    stunned.Tick(5).Mobs.Single().Result.Event==MobStrikeEvent.None&&
    stunned.Roster.Hp(a)==975&&stunned.Health(1).Alive,
    "stun preserves committed impact but prevents new monster launches");
Check(stunned.SetMobAttackRestricted(1,false)&&
    stunned.Tick(6).Mobs.Single().Result.Event==MobStrikeEvent.Started&&
    stunned.Tick(8).Mobs.Single().Result.AppliedDamage==25&&stunned.Roster.Hp(a)==950,
    "stun expiration allows future attacks without replaying missed swings");
// Native reinforced movement: speed derived from source distance and
// KeepTime, actual duration shortened by body radius and terrain.
var force=ReinforcedMovement.Plan(8,new(100,100),new(50,100),100,1000,false,20,nav,0)!.Value;
Check(force.Destination==new PursuitPoint(200,100)&&force.Speed==100&&force.Backward&&
    force.DurationMilliseconds==1000&&force.PositionAt(500)==new PursuitPoint(150,100),
    "native knockback uses timed projection, not teleport or normal run speed");
var pull=ReinforcedMovement.Plan(8,new(100,100),new(50,100),500,1000,true,20,nav,0)!.Value;
Check(pull.Destination==new PursuitPoint(70,100)&&pull.Speed==500&&!pull.Backward&&
    pull.DurationMilliseconds==60&&ReinforcedMovement.Plan(8,new(60,100),new(50,100),500,1000,true,20,nav,0)==null,
    "attraction clips at target body size and cannot cross its source");
var clipped=ReinforcedMovement.Plan(8,new(100,100),new(50,100),100,1000,false,20,new ForceWall(),0)!.Value;
Check(clipped.Destination.X is >=140 and <150&&clipped.DurationMilliseconds<1000&&
    clipped.PositionAt(clipped.EndMilliseconds)==clipped.Destination,
    "reinforced path stops before wall and reduces travel time without changing speed");
var forcedMap=Map(8);
forcedMap.Roster.Add(a,100,100,1000);
var forcedActor=new MobActor(8,new(100,100),new(0,100,500,20000),new(1500,30,0,1),new(3,10,5),10,1);
forcedMap.AddMob(1,forcedActor,new(0,5),new ConstantDamage(25));
forcedMap.ObserveDamage(1,a,10,1000,0);
Check(forcedActor.BeginReinforcedMovement(force)&&
    forcedMap.Tick(0).Mobs.Single().Result.Event==MobStrikeEvent.None&&
    forcedMap.Tick(5).Mobs.Single().Result.Motion.Position==new PursuitPoint(150,100)&&
    forcedMap.Tick(10).Mobs.Single().Result.Motion.Position==force.Destination&&
    forcedActor.ReinforcedAt(1000)==null&&forcedMap.Roster.Hp(a)==1000,
    "reinforced actor owns one trajectory and suppresses AI swings until arrival");
// Independent fine movement clock. AI and strike deadlines remain tenths.
var fine=Map(9);
fine.Roster.Add(a,100,0,1000);
MobActor FineActor()=>new(9,new(0,0),new(0,100,500,20000),new(1500,30,0,1),
    MobStepBudget.NativeSpeeds(33,127),10,1);
var fineActor=FineActor();var stationary=FineActor();
fine.AddMob(1,fineActor,new(0,5),damage);
fine.AddMob(2,stationary,new(0,5),damage);
fine.ObserveDamage(1,a,10,1000,0);
var finePlan=fine.Tick(0,fineMobMovement:true);
Check(fineActor.Position==new PursuitPoint(0,0)&&fineActor.Travel is {Speed:127}&&
    fine.ActiveFineMobCount==1&&finePlan.IndexBuilds==1,"fine tick plans without future displacement or scheduling idle actors");
Check(!fine.AdvanceMobMovement(25)&&fineActor.Position==new PursuitPoint(3,0)&&stationary.Position==new PursuitPoint(0,0),
    "25ms pulse advances only active native leg");
for(int i=0;i<3;i++)fine.AdvanceMobMovement(25);
Check(fineActor.Position==new PursuitPoint(12,0)&&fine.Roster.Hp(a)==1000&&fine.ActiveFineMobCount==1,
    "fine pulses conserve speed without launching attacks or building a new target index");
fine.Tick(1,fineMobMovement:true);
Check(fineActor.Position==new PursuitPoint(12,0),"combat tick does not double advance the movement clock");
fineActor.SetAbnormalMoveRate(0);
Check(fine.AdvanceMobMovement(25)&&fineActor.Position==new PursuitPoint(12,0)&&fine.ActiveFineMobCount==0,
    "movement restriction closes active leg before another fine step");
fineActor.SetAbnormalMoveRate(1000);
fine.Tick(2,fineMobMovement:true);
Check(fineActor.Travel is {Origin:{X:12,Y:0}}&&fine.ActiveFineMobCount==1,"released actor starts new leg with no blocked-time credit");
Check(fine.RemoveMob(1)&&fine.ActiveFineMobCount==0&&!fine.AdvanceMobMovement(25),"removed mob cannot survive in fine schedule");
var shortFine=Map(9);shortFine.Roster.Add(a,12,0,1000);
var shortActor=FineActor();shortFine.AddMob(1,shortActor,new(0,5),damage);
shortFine.ObserveDamage(1,a,10,1000,0);
shortFine.Tick(0,fineMobMovement:true);
Check(shortActor.Travel is {Destination:{X:2,Y:0}}&&shortActor.Position==new PursuitPoint(0,0),
    "short leg is announced even when shorter than a combat tick");
Check(shortFine.AdvanceMobMovement(100)&&shortActor.Position==new PursuitPoint(2,0)&&
    shortFine.ActiveFineMobCount==0&&shortFine.Roster.Hp(a)==1000,"short leg stops exactly without launching a swing");
// Forced movement begins between combat ticks, owns the fine schedule and
// retains its independent duration even when a normal movement restriction applies.
var forcedFine=Map(9);forcedFine.Roster.Add(a,100,100,1000);
var forcedFineActor=new MobActor(9,new(100,100),new(0,100,500,20000),new(1500,30,0,1),
    MobStepBudget.NativeSpeeds(33,127),10,1);
forcedFine.AddMob(1,forcedFineActor,new(0,5),damage);
forcedFine.Tick(0,fineMobMovement:true);
var fineForce=new ReinforcedMovement(new(100,100),new(200,100),100,true,75,1000);
Check(forcedFine.TryBeginMobReinforcedMovement(1,fineForce)&&forcedFine.ActiveFineMobCount==1&&
    forcedFineActor.Position==new PursuitPoint(100,100),"between-tick forced motion schedules an otherwise idle mob immediately");
Check(!forcedFine.AdvanceMobMovement(25)&&forcedFineActor.Position==new PursuitPoint(102,100)&&
    forcedFineActor.ReinforcedAt(100)==fineForce,"forced position follows the fine clock");
forcedFine.Tick(1,fineMobMovement:true);
Check(forcedFineActor.Position==new PursuitPoint(102,100)&&forcedFine.Roster.Hp(a)==1000&&
    forcedFine.ActiveFineMobCount==1,"combat tick does not advance forced travel twice or launch a swing");
forcedFineActor.SetAbnormalMoveRate(0);
Check(!forcedFine.AdvanceMobMovement(75)&&forcedFineActor.Position==new PursuitPoint(110,100),
    "forced displacement remains independent of ordinary movement rate");
var replacement=new ReinforcedMovement(new(110,100),new(110,110),100,false,175,100);
Check(forcedFine.TryBeginMobReinforcedMovement(1,replacement)&&!forcedFine.AdvanceMobMovement(25)&&
    forcedFineActor.Position==new PursuitPoint(110,102)&&forcedFine.ActiveFineMobCount==1,
    "replacement forced plan starts from the actual current position");
Check(forcedFine.AdvanceMobMovement(75)&&forcedFineActor.Position==replacement.Destination&&
    forcedFineActor.ReinforcedAt(275)==null&&forcedFine.ActiveFineMobCount==0,
    "forced arrival releases the fine schedule");
var deathPlan=new ReinforcedMovement(replacement.Destination,new(210,110),100,true,275,1000);
Check(forcedFine.TryBeginMobReinforcedMovement(1,deathPlan)&&
    forcedFine.ApplyPlayerHit(1,a,100,1000,2).Killed&&
    forcedFine.ActiveFineMobCount==0&&!forcedFine.AdvanceMobMovement(25)&&
    forcedFineActor.Position==replacement.Destination,"death removes forced travel before any further pulse");
Console.WriteLine($"{count} map combat checks passed");
if (count != 58) throw new Exception("Unexpected check count");

sealed class ConstantDamage(int damage) : IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim) => damage;
}
sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}

sealed class ForceWall : IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>from.X<150&&to.X<150;
}
