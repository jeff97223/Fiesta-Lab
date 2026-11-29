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
IMobTargeting selector = new EmuZoneTargeting();
TargetIdentity a = new(1, 1), b = new(2, 1), c = new(3, 1);
TargetCandidate C(TargetIdentity id, int x, int map = 1, bool alive = true) => new(id, map, x, 0, alive, true);
MapTargetIndex I(params TargetCandidate[] cs) => new(1, 64, cs);
MobTargetingProfile P(int code = 0, int cut = 500, int timeout = 20000) => new(code, 100, cut, timeout);
var s = new MobAggroState(1, 1);
TargetingDecision Think(MobAggroState mob, MapTargetIndex idx, int time, int code = 0, bool alive = true) =>
    mob.Think(idx, selector, 0, 0, 0, alive, P(code), time);
s.RecordDamage(a, 100, 2000, 0);
s.RecordDamage(b, 150, 1000, 0);
Check(s.Snapshot().Single(e => e.Id == a).Points == 200, "damage multiplied by per-mille rate");
Check(Think(s, I(C(a, 300), C(b, 45)), 0).Target == a, "threat outranks proximity outside sight");
s.RecordDamage(b, 100, 1000, 0);
Check(Think(s, I(C(a, 300), C(b, 45)), 0).Target == b, "competitor steals aggro after overtaking");
Check(!s.LastSightQueried, "passive skips sight");
Check(Think(s, I(C(a, 300), C(b, 501)), 1).Target == a && s.Snapshot().Count == 1, "distant threat purged only after cut");
Check(Think(s, I(C(a, 300)), 200).Target == a && s.Snapshot()[0].Points == 200, "no passive decay before timeout");
Check(Think(s, I(C(a, 300)), 201).Target is null && s.Snapshot().Count == 0, "timeout removes accumulated entry");
var ranged = new MobAggroState(1, 1);
ranged.RecordDamage(a, 100, 1000, 0);
ranged.RecordDamage(a, 50, 1000, 150);
Check(Think(ranged, I(C(a, 400)), 201).Target == a && ranged.Snapshot()[0].Points == 150, "ranged hit refreshes timeout and accumulates");
ranged.ReduceThreat(a, 60, 220);
Check(ranged.Snapshot()[0].Points == 90 && ranged.Snapshot()[0].LastHitTenths == 150, "explicit shed preserves incoming threat clock");
ranged.ReduceThreat(a, 100, 221); ranged.ReduceThreat(b, 10, 221);
Check(ranged.Snapshot().Count == 0, "shed clamps at zero and never creates entries");
ranged.RecordDamage(b, 100, 0, 222);
Check(ranged.Snapshot().Count == 0, "zero rate creates no threat");
ranged.AddThreat(a, 10, 223); ranged.RecordDamage(a, 100, 0, 224);
Check(ranged.Snapshot()[0].Points == 10 && ranged.Snapshot()[0].LastHitTenths == 224, "zero append refreshes existing entry");
ranged.RecordDamage(a, int.MaxValue, int.MaxValue, 225);
Check(ranged.Snapshot()[0].Points == int.MaxValue, "large damage saturates without negative overflow");
Check(Reject(() => ranged.AddThreat(a, 1, 224)) && Reject(() => ranged.AddThreat(a, -1, 225)), "backward time and negative points rejected");
var aggressive = new MobAggroState(1, 5);
Check(Think(aggressive, I(C(a, 45)), 0, 1).Target == a && aggressive.LastSightQueried &&
    aggressive.Snapshot()[0].Points == 5, "first sight acquisition seeds configurable threat");
Check(Think(aggressive, I(C(a, 300), C(b, 40)), 1, 1).Target == a && !aggressive.LastSightQueried, "existing valid threat skips spatial sight query");
aggressive.RecordDamage(b, 20, 1000, 2);
Check(Think(aggressive, I(C(a, 300), C(b, 400)), 2, 1).Target == b && !aggressive.LastSightQueried, "out-of-sight competitor from damage can steal");
Check(Think(aggressive, I(C(a, 501), C(b, 501), C(c, 45)), 3, 1).Target == c &&
    aggressive.LastSightQueried && aggressive.Snapshot().Count == 1, "purge then reacquire in same decision");
Check(Think(aggressive, I(C(new TargetIdentity(3, 2), 45)), 4, 0).Target is null, "reused handle does not inherit hate");
aggressive.AddThreat(a, 10, 5);
Check(Think(aggressive, I(C(a, 45, map: 2)), 5, 0).Target is null && aggressive.Snapshot().Count == 0, "cross-map target purged");
aggressive.AddThreat(a, 10, 6);
Check(Think(aggressive, I(C(a, 45)), 6, 1, alive: false).Target is null && aggressive.Snapshot().Count == 0, "death clears combat state");
Check(Reject(() => Think(aggressive, new MapTargetIndex(2, 64, []), 7, 1)), "wrong map index rejected");
aggressive.AddThreat(a, 10, 7); aggressive.Clear(7);
Check(aggressive.Snapshot().Count == 0 && aggressive.CurrentTarget is null, "explicit combat reset");
Console.WriteLine($"{count} aggro lifecycle checks passed");
if (count != 23) throw new Exception("Unexpected check count");
