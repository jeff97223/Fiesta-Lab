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
IMobTargeting ai = new EmuZoneTargeting();
TargetIdentity a = new(1, 10), b = new(2, 20);
TargetCandidate C(TargetIdentity id, int x, int map = 1, bool alive = true, bool eligible = true) =>
    new(id, map, x, 0, alive, eligible);
TargetingFrame F(int code, IReadOnlyList<TargetCandidate> candidates, IReadOnlyList<AggroEntry>? hate = null,
    int facing = 0, int now = 0, int cut = 500, int timeout = 20000, bool alive = true) =>
    new(1, 0, 0, facing, alive, new(code, 100, cut, timeout), now, candidates, hate ?? []);
Check(ai.Select(F(0, [C(a, 45)])).Target is null, "passive does not acquire on sight");
Check(ai.Select(F(0, [C(a, 45)], [new(a, 10, 0)])).Target == a, "passive retaliates from hate list");
Check(ai.Select(F(2, [C(a, 45)], [new(a, 10, 0)])).Target is null, "NoBrain never acquires");
Check(ai.Select(F(1, [C(a, 80), C(b, 45)])).Target == b, "aggressive chooses nearest to sight centre");
Check(ai.Select(F(1, [C(a, 140)])).Target is null && ai.Select(F(1, [C(a, 139)])).Target == a, "strict detection boundary");
Check(ai.Select(F(1, [C(a, 120)], facing: 90)).Target is null, "orientation affects sight");
Check(ai.Select(F(1, [C(a, 80), C(b, 45)], [new(a, 10, 0)])).Target == a, "hate precedes sight");
Check(ai.Select(F(0, [C(a, 80), C(b, 45)], [new(a, 10, 0), new(b, 20, 0)])).Target == b, "highest hate selected");
Check(ai.Select(F(1, [C(a, 45, map: 2)])).Target is null, "other map excluded");
Check(ai.Select(F(0, [C(a, 45, map: 2)], [new(a, 10, 0)])).RetainedHate.Count == 0, "other map hate removed");
Check(ai.Select(F(1, [C(a, 45, alive: false), C(b, 80)])).Target == b, "dead candidates ignored");
Check(ai.Select(F(0, [C(a, 45, eligible: false)], [new(a, 10, 0)])).RetainedHate.Count == 0, "ineligible hate removed");
Check(ai.Select(F(0, [C(new TargetIdentity(1, 11), 45)], [new(a, 10, 0)])).Target is null, "reused handle with new session does not inherit hate");
Check(ai.Select(F(0, [C(a, 501)], [new(a, 10, 0)])).RetainedHate.Count == 0 &&
    ai.Select(F(0, [C(a, 500)], [new(a, 10, 0)])).Target == a, "cut distance strict boundary");
Check(ai.Select(F(0, [C(a, 45)], [new(a, 10, 0)], now: 201)).Target is null &&
    ai.Select(F(0, [C(a, 45)], [new(a, 10, 0)], now: 200)).Target == a, "cut timeout strict boundary");
Check(ai.Select(F(0, [C(a, 45)], [new(a, 10, 0)], now: 21, timeout: 2999)).Target is null, "upstream timeout truncates whole seconds");
Check(!ai.Select(F(3, [C(a, 45)])).Supported && !ai.Select(F(5, [C(a, 45)])).Supported, "unimplemented policies explicitly unsupported");
Check(ai.Select(F(1, [C(a, 45)], alive: false)).Target is null, "dead scanner does not act");
Check(Reject(() => ai.Select(F(1, [C(a, 45), C(a, 80)]))), "duplicate local handle rejected");
Check(Reject(() => ai.Select(F(0, [C(a, 45)], [new(a, 10, 1)]))), "future hate timestamp rejected");
Console.WriteLine($"{count} targeting checks passed");
if (count != 20) throw new Exception("Unexpected check count");
