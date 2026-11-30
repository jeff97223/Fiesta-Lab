using FiestaLab.Core;
using FiestaLab.EmuZone;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
bool Reject<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (Exception e) when (e is T) { return true; }
}
var selector = new EmuZoneTargeting();
var nav = new OpenNavigation();
TargetIdentity a = new(1, 1), b = new(2, 1), replacement = new(1, 2);
bool sight = true;
PlayerAttackRules? rule = new(10, 5, 2000);
int calls = 0;
var resolver = new EmuZonePlayerAttackResolver(_ => rule, _ =>
{
    calls++;
    return new(60, 300, 400, 400);
}, mob => mob == 1 ? new(60, 150, 120) : new(60, 300, 240), 500);
MapCombatSimulation Map(int id, IMapPlayerAttackResolver? r = null) =>
    new(id, 64, selector, nav, (_, _, _) => sight, r);
MobActor Actor(int map) => new(map, new(0, 0), new(0, 100, 500, 20000),
    new(1500, 30, 0, 1), new(3, 10, 5), 10, 1);
var d = new ConstantDamage(20);
var map = Map(1, resolver); var actor = Actor(1);
map.Roster.Add(a, 11, 0, 100); map.Roster.Add(b, 10, 0, 100);
map.AddMob(1, actor, new(2, 5), d, maxHp: 200, reward: new(17, true));
map.AddMob(2, Actor(1), new(2, 5), d, maxHp: 1000);
var other = Map(2, resolver);
other.Roster.Add(a, 10, 0, 100);
other.AddMob(1, Actor(2), new(0, 5), d, maxHp: 200);
Check(map.TryPlayerAttack(a, 1, -1).Outcome == Outcome.Invalid, "negative clock rejected");
Check(map.TryPlayerAttack(new(3, 1), 1, 0).Outcome == Outcome.Missing &&
    map.TryPlayerAttack(a, 999, 0).Outcome == Outcome.Missing, "unknown identities rejected");
Check(map.TryPlayerAttack(a, 1, 0).Outcome == Outcome.OutOfRange && calls == 0, "range before damage resolver");
map.Roster.Move(a, 10, 0);
sight = false;
Check(map.TryPlayerAttack(a, 1, 0).Outcome == Outcome.Blocked && calls == 0, "visibility required");
sight = true; rule = null;
Check(map.TryPlayerAttack(a, 1, 0).Outcome == Outcome.Invalid && calls == 0, "missing authoritative profile");
rule = new(10, 0, 2000);
Check(Reject<InvalidOperationException>(() => map.TryPlayerAttack(a, 1, 0)) && calls == 0, "invalid rules rejected");
rule = new(10, 5, 2000);
var first = map.TryPlayerAttack(a, 1, 0);
Check(first.Outcome == Outcome.Ok && first.Hit?.AppliedDamage == 158 && map.Health(1).Hp == 42 && calls == 1, "real physical formula at exact range");
Check(actor.Hate.Single().Points == 316, "server threat coefficient applied");
Check(map.TryPlayerAttack(a, 2, 0).Outcome == Outcome.Cooldown && calls == 1, "cooldown shared across targets");
Check(map.TryPlayerAttack(a, 1, 4).Outcome == Outcome.Cooldown, "cannot strike before deadline");
Check(map.TryPlayerAttack(b, 2, 0).Hit?.AppliedDamage == 79 && map.Health(2).Hp == 921, "independent player cooldown and target defence");
Check(other.Health(1).Hp == 200, "other map unaffected");
var lethal = map.TryPlayerAttack(a, 1, 5);
Check(lethal.Outcome == Outcome.Ok && lethal.Hit?.AppliedDamage == 42 && lethal.Hit?.Killed == true, "next attack at exact deadline");
Check(map.Roster.Progress(a).Experience == 17 && map.DropCount == 1, "lethal intent invokes existing rewards");
Check(map.TryPlayerAttack(a, 1, 10).Outcome == Outcome.Missing && map.DropCount == 1, "corpse cannot award twice");
Check(map.TryPlayerAttack(b, 2, 4).Outcome == Outcome.Invalid, "past map input rejected");
map.Roster.SetEligible(b, false);
Check(map.TryPlayerAttack(b, 2, 5).Outcome == Outcome.Missing, "ineligible player rejected");
map.Roster.Remove(a); map.Roster.Add(replacement, 10, 0, 100);
Check(map.TryPlayerAttack(a, 2, 5).Outcome == Outcome.Missing &&
    map.TryPlayerAttack(replacement, 2, 5).Outcome == Outcome.Ok, "exact session identity and new session state");

var none = Map(1); none.Roster.Add(a, 10, 0, 100);
none.AddMob(1, Actor(1), new(0, 5), d);
Check(none.TryPlayerAttack(a, 1, 0).Outcome == Outcome.Invalid, "no implicit damage fallback");
var stub = new MutableResolver(); var fail = Map(1, stub);
fail.Roster.Add(a, 10, 0, 100);
fail.AddMob(1, Actor(1), new(0, 5), d, maxHp: 10);
stub.Damage = -1;
Check(Reject<InvalidOperationException>(() => fail.TryPlayerAttack(a, 1, 0)) && fail.Health(1).Hp == 10, "negative resolver result cannot damage");
stub.Damage = 0;
Check(fail.TryPlayerAttack(a, 1, 0).Outcome == Outcome.Ok && fail.Health(1).Hp == 10 &&
    fail.TryPlayerAttack(a, 1, 1).Outcome == Outcome.Cooldown, "zero damage consumes cadence");
stub.Damage = 10;
Check(fail.TryPlayerAttack(a, 1, 5).Hit?.Killed == true, "valid attack after cooldown");
var dead = Map(1, stub); dead.Roster.Add(a, 10, 0, 10);
dead.AddMob(1, Actor(1), new(0, 5), d); dead.ObserveDamage(1, a, 10, 1000, 0);
dead.Tick(0);
Check(dead.Roster.Hp(a) == 0 && dead.TryPlayerAttack(a, 1, 0).Outcome == Outcome.Missing, "dead player cannot attack");
var overflow = Map(1, stub); overflow.Roster.Add(a, 10, 0, 100, initialExperience: long.MaxValue);
overflow.AddMob(1, Actor(1), new(0, 5), d, maxHp: 10, reward: new(1, true));
Check(Reject<OverflowException>(() => overflow.TryPlayerAttack(a, 1, 0)) &&
    overflow.Health(1).Hp == 10 && overflow.DropCount == 0, "reward overflow prevents damage");
stub.Damage = 1;
Check(overflow.TryPlayerAttack(a, 1, 0).Outcome == Outcome.Ok && overflow.Health(1).Hp == 9, "failed hit does not consume cooldown");
Console.WriteLine($"{count} player attack checks passed");
if (count != 25) throw new Exception("Unexpected check count");

sealed class MutableResolver : IMapPlayerAttackResolver
{
    public int Damage { get; set; }
    public PlayerAttackRules? Rules(TargetIdentity attacker) => new PlayerAttackRules(10, 5, 1000);
    public int Calculate(TargetIdentity attacker, int mobId) => Damage;
}
sealed class ConstantDamage(int damage) : IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim) => damage;
}
sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
