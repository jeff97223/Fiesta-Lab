using FiestaLab.Core;
using FiestaLab.EmuZone;
using Fiesta.Emu.Zone.Combat;
using Fiesta.Emu.Zone.Parameter;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
var attack = new PhysicalAttackProfile(60, 300, 400, 400);
var weak = new PhysicalDefenseProfile(60, 150, 120);
var strong = new PhysicalDefenseProfile(60, 300, 240);
int Direct(PhysicalDefenseProfile p) => DamageCalculator.ResolveDamage(
    Combatant.FromBaseStats(60, [new(Stat.Str, 300), new(Stat.WCmin, 400), new(Stat.WCmax, 400)]),
    Combatant.FromBaseStats(p.Level, [new(Stat.Con, p.Constitution), new(Stat.AC, p.Armour)]),
    new AttackModifiers { RollPermille = 500, ForceCritical = false });
int weakDamage = Direct(weak), strongDamage = Direct(strong);
Check(weakDamage > 0 && weakDamage < 10000, "nonzero bounded fixture damage");
Check(strongDamage > 0 && strongDamage < weakDamage, "armour changes resolved damage");
var adapter = new EmuZoneDamage(_ => attack, _ => weak, 500);
var player = new PlayerState(new(0, 0), 0, 0);
var mob = new MobState(new(1, 0), 10000, 10000);
Check(adapter.Calculate(1, player, 9, mob) == weakDamage, "adapter matches direct upstream call");
var world = new WorldDirectory(mapId => new EmuZoneDamage(_ => attack, _ => mapId == 1 ? weak : strong, 500));
world.Register(1); world.Register(2); world.Register(3);
world.Join(1, 1, new(0, 0)); world.Join(2, 2, new(0, 0));
world.Spawn(1, 9, new(1, 0), 10000); world.Spawn(2, 9, new(1, 0), 10000);
Check(world.Attack(1, 9) == Outcome.Ok && world.Mob(1, 9).Hp == 10000 - weakDamage, "real formula used by attack path");
Check(world.Mob(2, 9).Hp == 10000, "other map unchanged");
Check(world.Attack(2, 9) == Outcome.Ok && world.Mob(2, 9).Hp == 10000 - strongDamage, "per-map defence profile");
Check(world.Attack(1, 9) == Outcome.Cooldown && world.Mob(1, 9).Hp == 10000 - weakDamage, "cooldown still enforced");
world.AdvanceActive(); world.AdvanceActive();
world.Spawn(1, 10, new(1, 0), weakDamage);
Check(world.Attack(1, 10) == Outcome.Ok && world.Mob(1, 10).Hp == 0, "resolved damage kills target");
Check(world.Player(1).Experience == 5 && world.Loot(1, 10) == Outcome.Ok && world.Player(1).Items == 1, "existing reward and loot path");
Check(world.Transfer(1, 3, new(0, 0)) == Outcome.Ok, "transfer constructs destination with adapter");
world.Spawn(3, 9, new(1, 0), 10000);
world.AdvanceActive(); world.AdvanceActive();
Check(world.Attack(1, 9) == Outcome.Ok && world.Mob(3, 9).Hp == 10000 - strongDamage, "new map retains integration");
var negative = new World(new ConstantDamage(-1));
negative.Join(1, new(0, 0)); negative.Spawn(1, new(1, 0), 10);
bool rejected = false;
try { negative.Attack(1, 1); } catch (InvalidOperationException) { rejected = true; }
Check(rejected && negative.Mob(1).Hp == 10 && negative.Player(1).Experience == 0 && !negative.HasDrop(1), "negative module result rejected before mutation");
var zero = new World(new ConstantDamage(0));
zero.Join(1, new(0, 0)); zero.Spawn(1, new(1, 0), 10);
Check(zero.Attack(1, 1) == Outcome.Ok && zero.Mob(1).Hp == 10 && zero.Attack(1, 1) == Outcome.Cooldown, "zero damage is not a kill and consumes cooldown");
// Deliberately use unequal table effects and a fixed damage roll. Natural
// STR/CON and equipment remain unchanged; free bonuses must be applied once.
Check(EmuZoneDamage.ResolvePhysical(attack with {FreeDamage=36},weak with {FreeArmour=15},500)==weakDamage+21,
    "physical damage applies native flat free WC minus free AC once");
var accuracyAttack=attack with {Dexterity=10,Aim=20};
var accuracyDefense=weak with {Dexterity=10,Evasion=30};
double neutralRate=EmuZoneDamage.NormalAccuracyPermille(accuracyAttack,accuracyDefense);
double improvedRate=EmuZoneDamage.NormalAccuracyPermille(accuracyAttack with {FreeAim=30},accuracyDefense);
double reducedRate=EmuZoneDamage.NormalAccuracyPermille(accuracyAttack,accuracyDefense with {FreeEvasion=30});
Check(improvedRate>neutralRate && reducedRate<neutralRate &&
    EmuZoneDamage.NormalAccuracyPermille(accuracyAttack with {FreeAim=30},accuracyDefense with {FreeEvasion=30})!=neutralRate,
    "free DEX hit and evasion ratings affect native accuracy independently");
int boundary=(int)neutralRate;
Check(boundary>=0 && boundary<999 &&
    EmuZoneDamage.ResolvePhysicalWithAccuracy(accuracyAttack,accuracyDefense,boundary,500)==0 &&
    EmuZoneDamage.ResolvePhysicalWithAccuracy(accuracyAttack with {FreeAim=30},accuracyDefense,boundary,500)>0,
    "same server accuracy roll misses before allocation and lands after allocation");
// Equal natural stats and rolls, different native free effect layers.
int Skill(PhysicalAttackProfile a,PhysicalDefenseProfile d,int accuracy=0)=>
    EmuZoneDamage.ResolvePhysicalSkill(a,d,20,20,1000,1000,1000,accuracy,500);
int phys=Skill(accuracyAttack,accuracyDefense);
Check(phys>0 && Skill(accuracyAttack with {FreeDamage=36},accuracyDefense with {FreeArmour=15})==phys+21,
    "physical skill applies native free WC/AC after its own weapon coefficients");
int Magic(int free=0,int resist=0,int aim=0,int evasion=0,int accuracy=0)=>
    EmuZoneDamage.ResolveMagicSkill(60,300,400,400,60,150,120,20,20,1000,1000,1000,accuracy,500,
        10,20,10,30,free,resist,aim,evasion);
int magic=Magic();
Check(magic>0 && Magic(36,15)==magic+21,
    "magical skill applies native free MA/MR independently of INT/MEN and gear");
Check(Skill(accuracyAttack,accuracyDefense,999)==0 &&
      Skill(accuracyAttack with {FreeAim=100},accuracyDefense,999)>0 &&
      Magic(accuracy:999)==0 && Magic(aim:100,accuracy:999)>0,
    "free DEX accuracy affects both physical and magical skill hit rolls");
Console.WriteLine($"Fixture damage: weak={weakDamage}, strong={strongDamage}");
Console.WriteLine($"{count} damage integration checks passed");
if (count != 19) throw new Exception("Unexpected check count");

sealed class ConstantDamage(int value) : IAttackDamage
{
    public int Calculate(int attackerId, PlayerState attacker, int defenderId, MobState defender) => value;
}
