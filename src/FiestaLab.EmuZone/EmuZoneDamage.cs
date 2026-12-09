using FiestaLab.Core;
using Fiesta.Emu.Zone.Combat;
using Fiesta.Emu.Zone.Parameter;

namespace FiestaLab.EmuZone;

// Original Fiesta Lab adapter to IkaronClaude's Apache-2.0 port.
// This narrow first slice resolves an already-landed physical hit, not a full swing.
public readonly record struct PhysicalAttackProfile(int Level, int Strength, int Minimum, int Maximum);
public readonly record struct PhysicalDefenseProfile(int Level, int Constitution, int Armour);

public sealed class EmuZoneDamage : IAttackDamage
{
    private readonly Func<int, PhysicalAttackProfile> attacks;
    private readonly Func<int, PhysicalDefenseProfile> defences;
    private readonly int rollPermille;
    public EmuZoneDamage(Func<int, PhysicalAttackProfile> attacks, Func<int, PhysicalDefenseProfile> defences, int rollPermille)
    {
        this.attacks = attacks ?? throw new ArgumentNullException(nameof(attacks));
        this.defences = defences ?? throw new ArgumentNullException(nameof(defences));
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        this.rollPermille = rollPermille;
    }
    public int Calculate(int attackerId, PlayerState attacker, int defenderId, MobState defender)
    {
        return ResolvePhysical(attacks(attackerId), defences(defenderId), rollPermille);
    }

    // First magic skill slice: use upstream magical rules and actual base/equipped stats.
    // Legacy deterministic callers use one roll; the populated host supplies independent
    // accuracy and damage rolls without changing the source skill/class parameters.
    public static int ResolveMagicSkill(int level,int intelligence,int minWeapon,int maxWeapon,
        int targetLevel,int mentalPower,int resistance,int minFlat,int maxFlat,int minRate,int maxRate,
        int hitRate,int rollPermille,int? damageRollPermille=null)
    {
        if (rollPermille is < 0 or > 1000 || damageRollPermille is < 0 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(rollPermille));
        var source = Combatant.FromBaseStats(level,
            [new(Stat.Int,intelligence),new(Stat.MAmin,minWeapon),new(Stat.MAmax,maxWeapon)]);
        var target = Combatant.FromBaseStats(targetLevel,[new(Stat.Men,mentalPower),new(Stat.MR,resistance)]);
        var accuracy = new Fiesta.Emu.Zone.Skill.ActiveSkillInfoServer((uint)hitRate,
            Fiesta.Emu.Zone.Skill.SkillHitType.ByLevelRatio);
        if (rollPermille >= DamageCalculator.SkillHitRate(source,target,accuracy)) return 0;
        var skill = new Fiesta.Emu.Zone.Skill.ActiveSkillInfo((uint)minFlat,(uint)minRate,(uint)maxFlat,(uint)maxRate);
        return DamageCalculator.ResolveDamage(source,target,
            new AttackModifiers {RollPermille=damageRollPermille ?? rollPermille,ForceCritical=false,Skill=skill},
            rule: EngagementRule.MagicalSkill);
    }

    public static int ResolvePhysical(PhysicalAttackProfile a, PhysicalDefenseProfile d, int rollPermille)
    {
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        if (a.Level <= 0 || d.Level <= 0 || a.Strength < 0 || a.Minimum < 0 ||
            a.Maximum < a.Minimum || d.Constitution < 0 || d.Armour < 0)
            throw new InvalidDataException("Invalid physical profile");
        var source = Combatant.FromBaseStats(a.Level, [new(Stat.Str, a.Strength), new(Stat.WCmin, a.Minimum), new(Stat.WCmax, a.Maximum)]);
        var target = Combatant.FromBaseStats(d.Level, [new(Stat.Con, d.Constitution), new(Stat.AC, d.Armour)]);
        return DamageCalculator.ResolveDamage(source, target, new AttackModifiers { RollPermille = rollPermille, ForceCritical = false });
    }
}
