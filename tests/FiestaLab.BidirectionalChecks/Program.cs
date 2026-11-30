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
MobActor Actor(int map) => new(map, new(0, 0), new(0, 100, 500, 20000),
    new(1500, 30, 0, 1), new(3, 10, 5), 10, 1);
TargetIdentity a = new(1, 1), b = new(2, 1);
var world = Map(1); var other = Map(2);
world.Roster.Add(a, 10, 0, 100); world.Roster.Add(b, 10, 0, 100);
other.Roster.Add(a, 10, 0, 100);
var actor = Actor(1);
var damage = new ConstantDamage(20);
world.AddMob(1, actor, new(2, 5), damage, maxHp: 100);
other.AddMob(1, Actor(2), new(2, 5), damage, maxHp: 80);
Check(world.Health(1) == new MapMobHealth(100, 100), "initial health");
Check(Reject(() => world.AddMob(2, Actor(1), new(2, 5), damage, maxHp: 0)), "zero max HP rejected");
Check(Reject(() => world.ApplyPlayerHit(1, a, -1, 1000, 0)) &&
    Reject(() => world.ApplyPlayerHit(1, a, 1, -1, 0)) && world.Health(1).Hp == 100, "invalid damage or rate leaves health unchanged");
Check(Reject(() => world.ApplyPlayerHit(1, new(3, 1), 10, 1000, 0)), "missing attacker rejected");
world.Roster.SetEligible(b, false);
Check(Reject(() => world.ApplyPlayerHit(1, b, 10, 1000, 0)), "ineligible attacker rejected");
world.Roster.SetEligible(b, true);
var first = world.ApplyPlayerHit(1, a, 30, 2000, 0);
Check(first.AppliedDamage == 30 && first.Health.Hp == 70 && !first.Killed, "nonlethal hit updates live HP");
Check(actor.Hate.Single().Points == 60, "same resolved hit generates threat");
Check(other.Health(1).Hp == 80, "same mob ID on other map unaffected");
Check(world.Tick(0).Mobs.Single().Result.Event == MobStrikeEvent.Started && actor.CurrentTarget == a, "mob retaliates after incoming hit");
Check(world.Tick(2).Mobs.Single().Result.AppliedDamage == 20 && world.Roster.Hp(a) == 80, "retaliation reduces attacker HP");
var second = world.ApplyPlayerHit(1, b, 35, 2000, 3);
Check(second.Health.Hp == 35 && !second.Killed, "second player deals damage to same mob");
Check(world.Tick(3).Mobs.Single().Result.Motion.Decision.Target == b, "higher threat switches target");
Check(Reject(() => world.ApplyPlayerHit(1, a, 1, 1000, 2)) && world.Health(1).Hp == 35, "past input rejected before mutation");
Check(world.Tick(5).Mobs.Single().Result.Event == MobStrikeEvent.Started, "new strike starts before lethal hit");
var kill = world.ApplyPlayerHit(1, b, 500, 1000, 6);
Check(kill.Killed && kill.AppliedDamage == 35 && kill.Health.Hp == 0 && !kill.Health.Alive, "lethal overkill clamps HP");
Check(actor.Hate.Single(e => e.Id == b).Points == 105, "overkill threat limited to actual HP lost");
Check(Reject(() => world.ApplyPlayerHit(1, a, 1, 1000, 6)) &&
    Reject(() => world.ObserveDamage(1, a, 1, 1000, 6)), "dead mob cannot receive another hit or threat");
Check(world.Tick(6).Mobs.Single().Result.Event == MobStrikeEvent.Cancelled &&
    world.Roster.Hp(b) == 100 && actor.Hate.Count == 0, "death cancels pending retaliation and clears hate");
Check(world.Tick(7).Mobs.Single().Result.Event == MobStrikeEvent.None, "dead actor cannot attack again");
Check(world.RemoveMob(1), "corpse can be removed");
world.AddMob(1, Actor(1), new(0, 5), damage, maxHp: 50);
Check(world.Health(1).Hp == 50 && world.Tick(8).Mobs.Single().Result.Event == MobStrikeEvent.None, "fresh actor has fresh health and no stale threat");
Console.WriteLine($"{count} bidirectional combat checks passed");
if (count != 21) throw new Exception("Unexpected check count");

sealed class ConstantDamage(int damage) : IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim) => damage;
}
sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
