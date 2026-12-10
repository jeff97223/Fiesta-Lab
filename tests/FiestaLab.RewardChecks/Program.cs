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
MapCombatSimulation Map(int id, bool visible = true) => new(id, 64, selector, nav, (_, _, _) => visible);
MobActor Actor(int map) => new(map, new(0, 0), new(0, 100, 500, 20000),
    new(1500, 30, 0, 1), new(3, 10, 5), 10, 1);
var damage = new ConstantDamage(20);
TargetIdentity a = new(1, 1), b = new(2, 1);
var world = Map(1); var other = Map(2);
world.Roster.Add(a, 10, 0, 100); world.Roster.Add(b, 10, 0, 100);
other.Roster.Add(b, 10, 0, 100);
var actor = Actor(1);
world.AddMob(1, actor, new(2, 5), damage, maxHp: 100, reward: new(17, true));
Check(Reject<ArgumentException>(() => world.AddMob(2, Actor(1), new(2, 5), damage, reward: new(-1, true))), "negative reward rejected");
var first = world.ApplyPlayerHit(1, a, 80, 2000, 0);
Check(!first.Killed && first.ExperienceAwarded == 0 && first.DropId is null && world.DropCount == 0, "no rewards before death");
Check(actor.Hate.Single().Points == 160 && world.Roster.Progress(a).Experience == 0, "threat is not XP");
var kill = world.ApplyPlayerHit(1, b, 500, 1000, 1);
long drop = kill.DropId ?? throw new Exception("Missing drop");
Check(kill.Killed && kill.ExperienceAwarded == 17 && kill.AppliedDamage == 20, "base XP on lethal hit");
Check(world.Roster.Progress(a).Experience == 0 && world.Roster.Progress(b).Experience == 17, "provisional last-hit ownership independent of highest hate");
Check(world.FindDrop(drop) == new MapLootDrop(drop, 1, b, new(0, 0)) && world.DropCount == 1, "drop at mob position with exact session owner");
Check(other.Roster.Progress(b).Experience == 0 && other.FindDrop(drop) is null, "map isolation");
Check(Reject<ArgumentException>(() => world.ApplyPlayerHit(1, a, 1, 1000, 1)) && world.DropCount == 1 && world.Roster.Progress(b).Experience == 17, "no duplicate kill rewards");
Check(world.TryLoot(drop, a, 10) == Outcome.NotOwner, "other player cannot loot");
world.Roster.Move(b, 11, 0);
Check(world.TryLoot(drop, b, 10) == Outcome.OutOfRange, "loot distance enforced");
world.Roster.Move(b, 10, 0); world.Roster.SetEligible(b, false);
Check(world.TryLoot(drop, b, 10) == Outcome.Missing && world.DropCount == 1, "ineligible collector cannot loot");
world.Roster.SetEligible(b, true);
Check(world.TryLoot(drop, b, 10) == Outcome.Ok && world.Roster.Progress(b) == new MapPlayerProgress(17, 1), "loot boundary and progress");
Check(world.TryLoot(drop, b, 10) == Outcome.Missing && world.Roster.Progress(b).Items == 1, "loot cannot be collected twice");
Check(world.RemoveMob(1), "remove dead actor");
world.AddMob(1, Actor(1), new(2, 5), damage, maxHp: 10, reward: new(31, true));
var k2 = world.ApplyPlayerHit(1, b, 10, 1000, 2);
long d2 = k2.DropId ?? throw new Exception("Missing second drop");
Check(d2 != drop && world.Roster.Progress(b).Experience == 48, "fresh lifetime unique drop and new XP");
world.Roster.Remove(b); world.Roster.Add(new(2, 2), 10, 0, 100, initialExperience: 48, initialItems: 1);
Check(world.TryLoot(d2, new(2, 2), 10) == Outcome.NotOwner, "new session does not inherit loot");
Check(world.ExpireDrop(d2) && !world.ExpireDrop(d2) && world.DropCount == 0, "explicit orphan drop cleanup");

var full = Map(1);
full.Roster.Add(a, 10, 0, 100, initialItems: 10);
full.AddMob(1, Actor(1), new(0, 5), damage, maxHp: 10, reward: new(0, true));
var k3 = full.ApplyPlayerHit(1, a, 10, 1000, 0);
long d3 = k3.DropId ?? throw new Exception("Missing token");
Check(k3.ExperienceAwarded == 0 && full.Roster.Progress(a).Experience == 0, "zero XP valid with loot");
Check(full.TryLoot(d3, a, 10) == Outcome.Full && full.FindDrop(d3) is not null && full.Roster.Progress(a).Items == 10, "full inventory leaves drop intact");
var hidden = Map(1, false);
hidden.Roster.Add(a, 10, 0, 100);
hidden.AddMob(1, Actor(1), new(0, 5), damage, maxHp: 10, reward: new(0, true));
long hd = hidden.ApplyPlayerHit(1, a, 10, 1000, 0).DropId ?? throw new Exception("Missing drop");
Check(hidden.TryLoot(hd, a, 10) == Outcome.Blocked && hidden.DropCount == 1, "visibility gate");
var overflow = Map(1); var oa = Actor(1);
overflow.Roster.Add(a, 10, 0, 100, initialExperience: long.MaxValue);
overflow.AddMob(1, oa, new(0, 5), damage, maxHp: 10, reward: new(1, true));
Check(Reject<OverflowException>(() => overflow.ApplyPlayerHit(1, a, 10, 1000, 0)) &&
    overflow.Health(1).Hp == 10 && oa.Hate.Count == 0 && overflow.DropCount == 0, "XP overflow rejected before HP and threat mutation");
var none = Map(1); none.Roster.Add(a, 10, 0, 100);
none.AddMob(1, Actor(1), new(0, 5), damage, maxHp: 10);
var k4 = none.ApplyPlayerHit(1, a, 10, 1000, 0);
Check(k4.Killed && k4.DropId is null && k4.ExperienceAwarded == 0 && none.DropCount == 0, "default mob no synthetic reward");
var dead = Map(1); dead.Roster.Add(a, 10, 0, 10);
dead.AddMob(1, Actor(1), new(0, 5), damage, maxHp: 10, reward: new(17, true));
long dd = dead.ApplyPlayerHit(1, a, 10, 1000, 0).DropId ?? throw new Exception("Missing drop");
dead.AddMob(2, Actor(1), new(0, 5), damage); dead.ObserveDamage(2, a, 10, 1000, 0);
dead.Tick(0);
Check(dead.Roster.Hp(a) == 0 && dead.TryLoot(dd, a, 10) == Outcome.Missing && dead.DropCount == 1, "dead collector cannot loot");
Check(dead.Roster.Progress(a).Experience == 17, "player death does not erase earned XP in prototype");
// Multiple independent original-style rolls are generated only on death.
var multi = Map(1); multi.Roster.Add(a,10,0,100); multi.Roster.Add(b,10,0,100);
int rolls=0;
multi.AddMob(1,Actor(1),new(2,5),damage,maxHp:10,
    reward:new MapMobReward(5,false) { RollItems=owner =>
    {
        if(owner!=a) throw new InvalidOperationException("Unexpected reward owner");
        rolls++;
        return new MapItemReward[]{new(3000,1),new(3000,2),new(3001,1)};
    }});
Check(!multi.ApplyPlayerHit(1,a,5,1000,0).Killed && rolls==0 && multi.DropCount==0,
    "nonlethal hits do not roll item rewards");
var multiKill=multi.ApplyPlayerHit(1,a,5,1000,1);
var generated=multi.CaptureVisibleItemDrops(a,100);
Check(multiKill.Killed && multiKill.ExperienceAwarded==5 && rolls==1 && generated.Count==3 &&
    generated.Select(d=>d.Id).Distinct().Count()==3 && generated.All(d=>d.Owner==a) &&
    generated.Select(d=>d.Item!.Value).SequenceEqual(new MapItemReward[]{new(3000,1),new(3000,2),new(3001,1)}),
    "one kill can generate multiple independent drops including repeated item IDs");
Check(Reject<ArgumentException>(()=>multi.ApplyPlayerHit(1,a,1,1000,1)) && rolls==1 &&
    multi.Roster.Progress(a).Experience==5,"dead mob does not roll or award again");
Check(multi.TryLootItem(generated[0].Id,b,100,_=>Outcome.Ok)==Outcome.NotOwner &&
    multi.TryLootItem(generated[0].Id,a,100,_=>Outcome.Ok)==Outcome.Ok &&
    multi.TryLootItem(generated[0].Id,a,100,_=>Outcome.Ok)==Outcome.Missing &&
    multi.DropCount==2,"each rolled drop is collected separately with existing ownership checks");
multi.AddMob(2,Actor(1),new(2,5),damage,maxHp:1,
    reward:new MapMobReward(2,false){RollItems=_=>Array.Empty<MapItemReward>()});
Check(multi.ApplyPlayerHit(2,a,1,1000,2) is {Killed:true,DropId:null,ExperienceAwarded:2} &&
    multi.DropCount==2,"zero random drops does not suppress earned XP");
// Native solo ground-item deadlines: floor milliseconds/100, release >=, erase >.
var timed = new MapCombatSimulation(1,64,selector,nav,(_,_,_)=>true,
    sleepEmptyMaps:true,itemLifetime:_=>new(299,599));
timed.Roster.Add(a,10,0,100); timed.Roster.Add(b,10,0,100);
timed.AddMob(1,Actor(1),new(2,5),damage,maxHp:1,
    reward:new MapMobReward(0,false){Item=new MapItemReward(3000,1)});
long td=timed.ApplyPlayerHit(1,a,1,1000,10).DropId!.Value;
Check(timed.FindDrop(td) is { ReleaseAt:12,EraseAfter:15,IsPublic:false },"native milliseconds truncate into separate deadlines");
timed.Tick(11);
Check(timed.TryLootItem(td,b,100,_=>Outcome.Ok)==Outcome.NotOwner,"reservation remains before deadline");
timed.Tick(12);
Check(timed.FindDrop(td) is {IsPublic:true} publicDrop && publicDrop.CanLoot(b),"reservation released at inclusive native threshold");
Check(timed.TryLootItem(td,b,100,_=>Outcome.Full)==Outcome.Full,"public loot still requires inventory capacity");
timed.Roster.Remove(a); timed.Roster.Remove(b);
timed.Tick(15);
Check(timed.FindDrop(td).HasValue,"item survives at exact erase tick");
timed.Tick(16);
Check(timed.FindDrop(td) is null && timed.DropCount==0,"expiry runs even without connected players");
timed.Roster.Add(b,10,0,100);
timed.AddMob(2,Actor(1),new(2,5),damage,maxHp:1,
    reward:new MapMobReward(0,false){Item=new MapItemReward(3000,1)});
long td2=timed.ApplyPlayerHit(2,b,1,1000,17).DropId!.Value;
Check(timed.TryLootItem(td2,b,100,_=>Outcome.Ok)==Outcome.Ok,"owner collects before release");
timed.Tick(30);
Check(timed.FindDrop(td2) is null && timed.DropCount==0,"collected drop is not recreated by timers");
Console.WriteLine($"{count} map reward checks passed");
if (count != 37) throw new Exception("Unexpected check count");

sealed class ConstantDamage(int damage) : IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim) => damage;
}
sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
