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
Console.WriteLine($"{count} map combat checks passed");
if (count != 19) throw new Exception("Unexpected check count");

sealed class ConstantDamage(int damage) : IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim) => damage;
}
sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
