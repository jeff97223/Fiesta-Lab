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
var reference = new EmuZoneTargeting();
var fast = new EmuZoneTargeting(true);
TargetIdentity a = new(1, 1), b = new(2, 1);
TargetCandidate C(TargetIdentity id, int x, bool alive = true) => new(id, 1, x, 0, alive, true);
TargetingFrame F(int policy = 1, bool alive = true) => new(1, 0, 0, 0, alive,
    new(policy, 100, 500, 20000), 100, Array.Empty<TargetCandidate>(), Array.Empty<AggroEntry>());
bool Same(TargetingFrame f)
{
    var x = reference.Select(f); var y = fast.Select(f);
    return x.Supported == y.Supported && x.Target == y.Target && x.RetainedHate.SequenceEqual(y.RetainedHate);
}
bool BothReject(TargetingFrame f) => Reject(() => reference.Select(f)) && Reject(() => fast.Select(f));
Check(Same(F(0)) && fast.Select(F(0)).Target is null, "empty passive frame");
Check(Same(F(1)) && fast.Select(F(1)).Target is null, "empty aggressive frame");
Check(Same(F(2)), "empty NoBrain frame");
Check(Same(F(3)) && !fast.Select(F(3)).Supported, "unsupported policy preserved");
Check(Same(F(1, false)) && Same(F(3, false)), "death and unsupported precedence preserved");
Check(BothReject(F() with { Facing = 180 }) && BothReject(F() with { MapId = 0 }), "invalid map or facing still rejected");
Check(BothReject(F() with { NowTenths = -1 }) && BothReject(F() with { NowTenths = int.MaxValue }), "invalid clock still rejected");
Check(BothReject(F() with { Profile = new(-1, 100, 500, 20000) }) &&
    BothReject(F() with { Profile = new(1, -1, 500, 20000) }), "invalid profile still rejected");
Check(Same(F() with { Hate = [new(a, 10, 0)] }), "nonempty hate still processed even without candidates");
Check(BothReject(F() with { Hate = [new(a, -1, 0)] }), "malformed hate not bypassed");
Check(BothReject(F() with { Candidates = [C(a, 45), C(a, 50)] }), "duplicate candidate not bypassed");
Check(Same(F() with { Candidates = [C(a, 45), C(b, 60)] }) &&
    fast.Select(F() with { Candidates = [C(a, 45)] }).Target == a, "sight result unchanged");
Check(Same(F() with { Candidates = [C(a, 45), C(b, 200)], Hate = [new(b, 20, 0)] }), "hate-first unchanged");
var random = new Random(98271);
bool equal = true;
for (int i = 0; i < 2000; i++)
{
    var candidates = Enumerable.Range(1, random.Next(0, 9)).Select(j =>
        new TargetCandidate(new((ushort)j, 1), 1, random.Next(-600, 601),
            random.Next(-600, 601), random.Next(4) != 0, random.Next(4) != 0)).ToArray();
    var hate = Enumerable.Range(1, random.Next(0, 9)).Select(j =>
        new AggroEntry(new((ushort)j, 1), random.Next(1, 500), random.Next(101))).ToArray();
    var f = F(random.Next(5), random.Next(4) != 0) with
    {
        X = random.Next(-200, 201), Y = random.Next(-200, 201), Facing = random.Next(180),
        Candidates = candidates, Hate = hate
    };
    equal &= Same(f);
}
Check(equal, "2000 seeded reference comparisons");
Console.WriteLine($"{count} empty targeting fast-path checks passed");
if (count != 14) throw new Exception("Unexpected check count");
