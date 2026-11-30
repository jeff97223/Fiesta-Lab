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
var damage = new ConstantDamage(20);
TargetIdentity a = new(1, 1);
MapCombatSimulation Map(bool sleep) => new(1, 64, selector, nav, (_, _, _) => true, sleepEmptyMaps: sleep);
MobActor Actor(int policy = 0, int follow = 1500) => new(1, new(0, 0), new(policy, 100, 500, 20000),
    new(follow, 0, 1, 1), new(3, 10, 5), 10, 1);

var m = Map(true);
m.AddMob(1, Actor(1), new(2, 5), damage);
var first = m.Tick(0);
Check(!first.Sleeping && first.IndexBuilds == 1 && first.Mobs.Count == 1, "first empty tick drains state");
var asleep = m.Tick(1);
Check(asleep.Sleeping && asleep.IndexBuilds == 0 && asleep.Mobs.Count == 0, "settled map sleeps without index or actors");
Check(Reject(() => m.Tick(1)), "sleep still advances map clock");
m.Roster.Add(a, 10, 0, 100);
Check(m.Tick(1000).Mobs.Single().Result.Event == MobStrikeEvent.Started, "player arrival wakes immediately after long sleep");
m.Roster.Remove(a);
var cancel = m.Tick(1001);
Check(!cancel.Sleeping && cancel.Mobs.Single().Result.Event == MobStrikeEvent.Cancelled, "last departure cancels pending strike");
Check(m.Tick(1002).Sleeping, "sleep only after cancelling strike");
m.AddMob(2, Actor(), new(0, 5), damage);
Check(!m.Tick(1003).Sleeping && m.Tick(1004).Sleeping, "new actor invalidates settled flag");
Check(m.RemoveMob(2) && !m.Tick(1005).Sleeping && m.Tick(1006).Sleeping, "actor removal invalidates settled flag");
m.SetFacing(1, 90);
Check(!m.Tick(1007).Sleeping && m.Tick(1008).Sleeping, "orientation update invalidates settled flag");
m.Roster.Add(a, 10, 0, 100); m.Roster.SetEligible(a, false);
Check(!m.Tick(1009).Sleeping && !m.Tick(1010).Sleeping, "connected ineligible player prevents sleep");
m.Roster.Remove(a);
m.Tick(1011);
Check(m.Tick(1012).Sleeping, "empty roster sleeps again");
m.Roster.Add(a, 10, 0, 100);
m.ObserveDamage(1, a, 10, 1000, 1013);
m.Roster.Remove(a);
Check(!m.Tick(1013).Sleeping && m.Tick(1014).Sleeping, "input between ticks invalidates sleep even if attacker leaves");

var ret = Map(true); var runner = Actor(follow: 15);
ret.AddMob(1, runner, new(0, 5), damage);
ret.Roster.Add(a, 100, 0, 100); ret.ObserveDamage(1, a, 10, 1000, 0);
ret.Tick(0); ret.Tick(1);
Check(ret.Tick(2).Mobs.Single().Result.Motion.Decision.Action == PursuitAction.ReturnHome && runner.Position.X == 15, "return initiated");
ret.Roster.Remove(a);
Check(!ret.Tick(3).Sleeping && runner.Position.X == 10, "return continues after last player leaves");
Check(!ret.Tick(4).Sleeping && runner.Position.X == 5, "map stays awake during return");
Check(!ret.Tick(5).Sleeping && runner.Position.X == 0, "arrival still processed");
Check(!ret.Tick(6).Sleeping && ret.Tick(7).Sleeping, "settle after return state completes");
var classic = Map(false);
classic.AddMob(1, Actor(), new(0, 5), damage);
Check(!classic.Tick(0).Sleeping && classic.Tick(1).Mobs.Count == 1, "default preserves original scheduling");

var full = Map(false); var opt = Map(true);
foreach (var x in new[]{full,opt}) x.AddMob(1, Actor(1), new(2, 5), damage);
bool equal = true;
for(int t = 0; t < 50; t++)
{
    if(t == 10 || t == 30)
        foreach(var x in new[]{full,opt}) x.Roster.Add(a, 10, 0, 1000);
    if(t == 20 || t == 40)
        foreach(var x in new[]{full,opt}) x.Roster.Remove(a);
    var f = full.Tick(t); var o = opt.Tick(t);
    if(o.Sleeping)
    {
        equal &= f.Mobs.All(x => x.Result.Event == MobStrikeEvent.None &&
            x.Result.Motion.Decision.Action == PursuitAction.Idle);
    }
    else equal &= f.Mobs.SequenceEqual(o.Mobs);
    if(full.Roster.Count != 0) equal &= full.Roster.Hp(a) == opt.Roster.Hp(a);
}
Check(equal, "wake sleep cycles match original observable combat");
Console.WriteLine($"{count} empty map sleep checks passed");
if(count != 19) throw new Exception("Unexpected check count");

sealed class ConstantDamage(int damage) : IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim) => damage;
}
sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
