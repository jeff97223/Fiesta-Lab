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
