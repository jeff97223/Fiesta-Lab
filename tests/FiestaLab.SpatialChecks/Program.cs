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
TargetIdentity Id(int n) => new((ushort)n, 1);
TargetCandidate C(int n, int x, int y = 0, int map = 1, bool alive = true, bool eligible = true) =>
    new(Id(n), map, x, y, alive, eligible);
MobTargetingProfile P(int code = 1, int range = 100, int cut = 500) => new(code, range, cut, 20000);
var source = new List<TargetCandidate> { C(1, 45), C(2, 139), C(3, 500), C(4, -60), C(5, -61),
    C(6, 45, map: 2), C(7, 42, alive: false), C(8, 40, eligible: false), C(9, 40, -5), C(10, 40, 5) };
var index = new MapTargetIndex(1, 64, source);
TargetingFrame F(MobTargetingProfile p, IReadOnlyList<AggroEntry>? hate = null, int facing = 0, bool alive = true) =>
    index.BuildFrame(0, 0, facing, alive, p, 0, hate ?? []);
bool Equal(TargetingDecision a, TargetingDecision b) => a.Supported == b.Supported &&
    a.Target == b.Target && a.RetainedHate.SequenceEqual(b.RetainedHate);
Check(index.CandidateCount == 7, "local living eligible candidates indexed");
Check(F(P()).Candidates.All(c => c.MapId == 1 && c.Alive && c.Eligible), "map and eligibility isolation");
Check(F(P()).Candidates.Any(c => c.Id == Id(2)), "forward-offset sight covered");
Check(F(P()).Candidates.Any(c => c.Id == Id(5)), "negative coordinates broad phase covered");
Check(!F(P()).Candidates.Any(c => c.Id == Id(3)), "distant non-hate candidate excluded");
Check(F(P(), [new(Id(3), 10, 0)]).Candidates.Any(c => c.Id == Id(3)), "distant hate target retained for purge");
Check(selector.Select(F(P(0), [new(Id(3), 10, 0)])).Target == Id(3), "passive still targets at cut boundary");
Check(selector.Select(F(P(0, cut: 499), [new(Id(3), 10, 0)])).Target is null, "selector still purges distant hate");
Check(F(P(0)).Candidates.Count == 0 && F(P(2)).Candidates.Count == 0, "passive and NoBrain skip sight scan");
Check(F(P(1, 0)).Candidates.Count == 0, "zero range skip scan");
Check(F(P(), [new(new TargetIdentity(3, 2), 10, 0)]).Candidates.All(c => c.Id.Handle != 3), "no stale session resurrection");
Check(F(P(), [new(Id(1), 10, 0)]).Candidates.Count(c => c.Id == Id(1)) == 1, "hate and sight deduplicated");
Check(F(P()).Candidates.Select(c => c.Id.Handle).SequenceEqual(new ushort[] {1,2,4,5,9,10}), "source iteration order preserved");
Check(F(P(), alive: false).Candidates.Count == 0, "dead mob skips sight");
Check(!selector.Select(F(P(3))).Supported, "unsupported policy unchanged");
source.Clear();
Check(index.CandidateCount == 7 && F(P()).Candidates.Count == 6, "immutable snapshot independent of source mutation");
Check(Reject(() => new MapTargetIndex(1, 0, [])) && Reject(() => new MapTargetIndex(1, 64, [C(1, 0), C(1, 1)])), "invalid grid and duplicate handle rejected");
var far = Enumerable.Range(1, 1000).Select(i => C(i, i * 900, 0)).ToArray();
var sparse = new MapTargetIndex(1, 64, far);
Check(sparse.BuildFrame(0, 0, 0, true, P(), 0, []).Candidates.Count == 0, "sparse local query excludes all 1000 distant candidates");
var tiny = new MapTargetIndex(1, 1, far);
Check(tiny.BuildFrame(0, 0, 0, true, P(range: 1000000), 0, []).Candidates.Count == 1000, "huge query walks occupied buckets not empty cells");
var random = new Random(12345);
int comparisons = 0;
for (int run = 0; run < 200; run++)
{
    var all = Enumerable.Range(1, 180).Select(i => C(i, random.Next(-2000, 2001),
        random.Next(-2000, 2001), i % 13 == 0 ? 2 : 1, i % 17 != 0, i % 19 != 0)).ToArray();
    var h = new AggroEntry[] { new(Id(3), 10, 0), new(Id(13), 99, 0), new(Id(100), 20, 1) };
    var profile = P(run % 6, random.Next(0, 1200), random.Next(0, 2000));
    int x = random.Next(-500, 501), y = random.Next(-500, 501), angle = random.Next(180), now = random.Next(1, 500);
    var full = new TargetingFrame(1, x, y, angle, true, profile, now, all, h);
    var filtered = new MapTargetIndex(1, run % 2 == 0 ? 64 : 250, all)
        .BuildFrame(x, y, angle, true, profile, now, h);
    if (!Equal(selector.Select(full), selector.Select(filtered)))
        throw new Exception("Indexed decision differs from full scan at case " + run);
    comparisons++;
}
Check(comparisons == 200, "200 seeded differential scenarios agree with full scan");
Console.WriteLine($"{count} spatial targeting checks passed");
if (count != 20) throw new Exception("Unexpected check count");
