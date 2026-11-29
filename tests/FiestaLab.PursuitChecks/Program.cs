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
TargetIdentity a = new(1, 1), b = new(2, 1);
PursuitPoint Pt(int x) => new(x, 0);
TargetCandidate C(TargetIdentity id, int x, int map = 1, bool alive = true, bool eligible = true) =>
    new(id, map, x, 0, alive, eligible);
MobPursuitProfile P(int follow = 1500, int walk = 80, int reset = 0, int back = 1) => new(follow, walk, reset, back);
var p = new MobPursuitState(1, Pt(0), P());
Check(p.Decide(Pt(0), null, 20).Action == PursuitAction.Idle, "no target no chase");
Check(p.Decide(Pt(0), C(a, 20), 20).Action == PursuitAction.AttackInRange, "attack range inclusive");
Check(p.Decide(Pt(0), C(a, 80), 20).Action == PursuitAction.WalkToward, "walk threshold inclusive");
Check(p.Decide(Pt(0), C(a, 81), 20) == new PursuitDecision(PursuitAction.RunToward, Pt(81), a), "run outside walk threshold");
Check(p.Decide(Pt(1500), C(a, 1600), 20).Action == PursuitAction.RunToward, "exact follow boundary continues");
Check(p.Decide(Pt(1501), C(a, 1600), 20).Action == PursuitAction.ReturnHome && p.Returning, "past follow boundary returns");
Check(p.Decide(Pt(1000), C(b, 1010), 20) == new PursuitDecision(PursuitAction.ReturnHome, Pt(0), null), "return phase persists despite target change");
Check(p.Decide(Pt(0), C(b, 10), 20).Action == PursuitAction.Idle && !p.Returning, "return completion");
Check(p.Decide(Pt(0), C(b, 10), 20).Target == b, "fresh decision after return");
p.ObserveHit(Pt(900));
Check(p.Anchor == Pt(900) && p.Home == Pt(0), "received hit moves anchor not spawn");
Check(p.Decide(Pt(2200), C(a, 2300), 20).Action == PursuitAction.RunToward, "moving anchor extends chase");
var fixedAnchor = new MobPursuitState(1, Pt(0), P(reset: 1));
fixedAnchor.ObserveHit(Pt(900));
Check(fixedAnchor.Anchor == Pt(0) && fixedAnchor.Decide(Pt(2200), C(a, 2300), 20).Action == PursuitAction.ReturnHome, "fixed anchor variant");
var stay = new MobPursuitState(1, Pt(0), P(back: 0));
Check(stay.Decide(Pt(1600), C(a, 1700), 20).Action == PursuitAction.StopChase && stay.Home == Pt(1600) && stay.Anchor == Pt(1600), "nonreturning mob reanchors");
Check(stay.Decide(Pt(1600), C(a, 1700), 20).Action == PursuitAction.RunToward, "new chase from new anchor");
var unlimited = new MobPursuitState(1, Pt(0), P(follow: 0, walk: 0));
Check(unlimited.Decide(Pt(100000), C(a, 100030), 20).Action == PursuitAction.RunToward, "zero follow and walk limits disabled");
Check(unlimited.Decide(Pt(0), C(a, 10, map: 2), 20).Action == PursuitAction.Idle, "other map rejected");
Check(unlimited.Decide(Pt(0), C(a, 10, alive: false), 20).Action == PursuitAction.Idle &&
    unlimited.Decide(Pt(0), C(a, 10, eligible: false), 20).Action == PursuitAction.Idle, "dead and ineligible rejected");
Check(fixedAnchor.Decide(Pt(2200), null, 20, alive: false).Action == PursuitAction.Idle && !fixedAnchor.Returning, "dead mob cancels return");
fixedAnchor.Respawn(Pt(25));
Check(fixedAnchor.Home == Pt(25) && fixedAnchor.Anchor == Pt(25) && !fixedAnchor.Returning, "respawn resets anchors");
Check(Reject(() => new MobPursuitState(1, Pt(0), P(reset: 2))) && Reject(() => p.Decide(Pt(0), C(a, 1), -1)), "invalid profile or weapon range rejected");
var index = new MapTargetIndex(1, 64, [C(a, 1800), C(b, 1650)]);
Check(index.Find(a)?.Id == a && index.Find(new TargetIdentity(1, 2)) is null, "lookup exact session");
var aggro = new MobAggroState(1, 1);
var selector = new EmuZoneTargeting();
aggro.AddThreat(a, 100, 0);
aggro.AddThreat(b, 10, 0);
var d = aggro.Think(index, selector, 1600, 0, 0, true, new(0, 100, 500, 20000), 0);
var integration = new MobPursuitState(1, Pt(0), P());
Check(d.Target == a && integration.Decide(Pt(1600), index.Find(a), 20).Action == PursuitAction.ReturnHome, "selected hate target reaches pursuit decision");
Check(aggro.Snapshot().Count == 2 && aggro.CurrentTarget == a, "chase cutoff does not erase hate");
Console.WriteLine($"{count} pursuit checks passed");
if (count != 23) throw new Exception("Unexpected check count");
