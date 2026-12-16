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
PursuitPoint P(int x, int y = 0) => new(x, y);
TargetIdentity a = new(1, 1), b = new(2, 1);
PursuitDecision D(PursuitAction action, int x, int y = 0) => new(action, P(x, y), a);
var nav = new OpenNavigation();
var m = new MobMotion(new(3, 10, 5));
Check(m.Step(1, P(0), D(PursuitAction.RunToward, 100), 10, nav).Position == P(10), "run budget");
Check(m.Step(1, P(0), D(PursuitAction.WalkToward, 100), 10, nav).Position == P(3), "walk budget");
Check(m.Step(1, P(0), D(PursuitAction.ReturnHome, 100), 10, nav).Position == P(5), "return budget independent of attack range");
Check(m.Step(1, P(0), D(PursuitAction.RunToward, 13), 10, nav).Position == P(3), "stop at attack range");
Check(m.Step(1, P(0), D(PursuitAction.RunToward, 2), 0, nav).Position == P(2), "no overshoot");
Check(m.Step(1, P(0), D(PursuitAction.RunToward, -100), 10, nav).Position == P(-10), "negative coordinates");
var diagonal = m.Step(1, P(0), D(PursuitAction.RunToward, 100, 100), 0, nav).Position;
Check(diagonal.X == diagonal.Y && diagonal.X > 0 && diagonal.X * diagonal.X + diagonal.Y * diagonal.Y <= 100, "diagonal respects distance budget");
Check(new MobMotion(new(1, 1, 1)).Step(1, P(0), D(PursuitAction.RunToward, 5, 5), 0, nav).Position == P(1), "small diagonal makes progress");
Check(m.Step(1, P(0), D(PursuitAction.AttackInRange, 5), 10, nav).Position == P(0), "attack intention does not move");
var wall = new WallNavigation(5);
var blocked = m.Step(1, P(0), D(PursuitAction.RunToward, 100), 0, wall);
Check(blocked.Blocked && blocked.Position == P(0), "whole-segment wall blocks tunnelling");
Check(Reject(() => new MobMotion(new(10, 3, 1))), "invalid speed budget rejected");
Check(Reject(() => m.Step(0, P(0), D(PursuitAction.RunToward, 3), 0, nav)), "invalid map rejected");

// Synthetic numeric profiles exercise the native unit conversion without
// changing historical fixture step budgets.
PursuitPoint NativeTen(PursuitAction action,int rate=1000)
{
    var native=new MobMotion(MobStepBudget.NativeSpeeds(33,127));
    var p=P(0);
    for(int i=0;i<10;i++)p=native.Step(1,p,D(action,10000),0,nav,rate).Position;
    return p;
}
Check(NativeTen(PursuitAction.RunToward)==P(127),"native run carries fractional distance over one second");
Check(NativeTen(PursuitAction.WalkToward)==P(33),"native walk uses separate original speed");
Check(NativeTen(PursuitAction.ReturnHome)==P(127),"native return uses run speed");
Check(NativeTen(PursuitAction.RunToward,850)==P(107),"native rate is applied before conversion to tick distance");
var zeroNative=new MobMotion(MobStepBudget.NativeSpeeds(0,0));
Check(zeroNative.Step(1,P(0),D(PursuitAction.RunToward,100),0,nav).Position==P(0),"native zero speed does not invent movement");
var rateChange=new MobMotion(MobStepBudget.NativeSpeeds(33,127));
var runStart=rateChange.Step(1,P(0),D(PursuitAction.RunToward,100),0,nav).Position;
Check(runStart==P(12)&&rateChange.Step(1,runStart,D(PursuitAction.RunToward,100),0,nav,500).Position==P(18),"native rate change resets fractional carry");
Check(Reject(()=>MobStepBudget.NativeSpeeds(-1,100)),"invalid native speed rejected");
var nativeIdle=new MobMotion(MobStepBudget.NativeSpeeds(33,127));
var idleStart=nativeIdle.Step(1,P(0),D(PursuitAction.RunToward,100),0,nav).Position;
_ = nativeIdle.Step(1,idleStart,D(PursuitAction.Idle,0),0,nav);
Check(nativeIdle.Step(1,idleStart,D(PursuitAction.RunToward,100),0,nav).Position==P(24),"native idle discards fraction without movement credit");

var diagonalNative=new MobMotion(MobStepBudget.NativeSpeeds(33,127));
var diagonalPos=P(0);
for(int i=0;i<10;i++)diagonalPos=diagonalNative.Step(1,diagonalPos,D(PursuitAction.RunToward,1000,1000),0,nav).Position;
Check(diagonalPos==P(89,89)&&diagonalNative.Travel is {Origin:{X:0,Y:0},Destination:{X:1000,Y:1000},Speed:127,Running:true},
    "native diagonal accumulates elapsed motion from stable origin");
var nativeBlocked=new MobMotion(MobStepBudget.NativeSpeeds(33,127));
Check(nativeBlocked.Step(1,P(0),D(PursuitAction.RunToward,100),0,new WallNavigation(50)).Blocked&&nativeBlocked.Travel is null,
    "native full leg must be validated before announcement");
var nativeArrival=new MobMotion(MobStepBudget.NativeSpeeds(33,127));
Check(nativeArrival.Step(1,P(0),D(PursuitAction.RunToward,7),0,nav).Position==P(7)&&nativeArrival.Travel is null,
    "native arrival closes the leg without overshoot");
var nativeSlow=new MobMotion(MobStepBudget.NativeSpeeds(1,1));
var nativeSlowPos=P(0);
for(int i=0;i<10;i++)nativeSlowPos=nativeSlow.Step(1,nativeSlowPos,D(PursuitAction.RunToward,10),0,nav).Position;
Check(nativeSlowPos==P(1)&&nativeSlow.Travel is {Speed:1},"native sub-unit ticks retain the active leg");
var nativeTurn=new MobMotion(MobStepBudget.NativeSpeeds(33,127));
var nativeTurnPos=nativeTurn.Step(1,P(0),D(PursuitAction.RunToward,100),0,nav).Position;
Check(nativeTurn.Step(1,nativeTurnPos,D(PursuitAction.RunToward,12,100),0,nav).Position==P(12,12)&&
    nativeTurn.Travel is {Origin:{X:12,Y:0},Destination:{X:12,Y:100}},"redirect starts at actual authoritative position");
var selector = new EmuZoneTargeting();
MapTargetIndex I(params TargetCandidate[] c) => new(1, 64, c);
TargetCandidate C(TargetIdentity id, int x, int map = 1, bool alive = true) => new(id, map, x, 0, alive, true);
MobActor A(int policy = 1) => new(1, P(0), new(policy, 100, 500, 20000),
    new(1500, 30, 0, 1), new(3, 10, 5), 10, 1);
var actor = A();
var first = actor.Tick(I(C(a, 45)), selector, nav, 0, 0);
Check(first.Decision.Action == PursuitAction.RunToward && first.Position == P(10) && actor.CurrentTarget == a, "sight to actual movement");
var second = actor.Tick(I(C(a, 45)), selector, nav, 0, 1);
Check(second.Position == P(20) && !actor.LastSightQueried, "chase uses retained threat");
var third = actor.Tick(I(C(a, 45)), selector, nav, 0, 2);
Check(third.Decision.Action == PursuitAction.WalkToward && third.Position == P(23), "switch to walking");
for (int t = 3; t <= 6; t++) actor.Tick(I(C(a, 45)), selector, nav, 0, t);
Check(actor.Position == P(35), "multiple ticks reach attack boundary");
var attack = actor.Tick(I(C(a, 45)), selector, nav, 0, 7);
Check(attack.Decision.Action == PursuitAction.AttackInRange && attack.Position == P(35), "in-range intention emitted");
Check(Reject(() => actor.Tick(I(C(a, 45)), selector, nav, 0, 7)) && actor.Position == P(35), "duplicate tick cannot move");
actor.ObserveDamage(b, 100, 1000, 8);
var steal = actor.Tick(I(C(a, 45), C(b, 100)), selector, nav, 0, 8);
Check(steal.Decision.Target == b && steal.Position == P(45), "aggro switch redirects physical movement");
var lost = actor.Tick(I(C(b, 100, map: 2)), selector, nav, 0, 9);
Check(lost.Decision.Action == PursuitAction.Idle && lost.Position == P(45), "cross-map target stops movement");
var passive = A(0);
Check(passive.Tick(I(C(a, 45)), selector, nav, 0, 0).Position == P(0), "passive stays idle without threat");
passive.ObserveDamage(a, 10, 1000, 1);
Check(passive.Tick(I(C(a, 45)), selector, wall, 0, 1).Blocked && passive.Position == P(0), "actor respects wall");
Check(passive.Tick(I(C(a, 45)), selector, nav, 0, 2, alive: false).Position == P(0) && passive.Hate.Count == 0, "dead actor cannot move");
var returning = new MobActor(1, P(0), new(0, 100, 500, 20000), new(15, 0, 1, 1), new(3, 10, 5), 10, 1);
returning.ObserveDamage(a, 10, 1000, 0);
returning.Tick(I(C(a, 100)), selector, nav, 0, 0);
returning.Tick(I(C(a, 100)), selector, nav, 0, 1);
var back = returning.Tick(I(C(a, 100)), selector, nav, 0, 2);
Check(back.Decision.Action == PursuitAction.ReturnHome && back.Position == P(15) && returning.Hate.Count == 1, "return moves without erasing hate");
for (int t = 3; t <= 5; t++) returning.Tick(I(C(a, 100)), selector, nav, 0, t);
Check(returning.Position == P(0), "return reaches home");
Check(returning.Tick(I(C(a, 100)), selector, nav, 0, 6).Decision.Action == PursuitAction.Idle, "arrival closes return phase");
Console.WriteLine($"{count} mob movement checks passed");
if (count != 39) throw new Exception("Unexpected check count");

sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
sealed class WallNavigation(int x) : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) =>
        !(Math.Min(from.X, to.X) <= x && Math.Max(from.X, to.X) >= x);
}
