using FiestaLab.EmuZone;
namespace FiestaLab.Content;

// No guessing the meaning of raw timing values or a missing Strength statistic.
public static class MobPhysicalStrikeProfiles
{
    public static PhysicalAttackProfile Create(MobDefinition mob, MobAttackDefinition weapon, int strength)
    {
        ArgumentNullException.ThrowIfNull(mob);
        ArgumentNullException.ThrowIfNull(weapon);
        if (!mob.Fightable || mob.Level <= 0 || strength < 0 || weapon.MobId != mob.Id ||
            !string.Equals(mob.Name, weapon.MobName, StringComparison.OrdinalIgnoreCase) ||
            weapon.Index != 0 || weapon.Skill != "-" || weapon.HitType != 0 || weapon.Issues != WeaponIssue.None)
            throw new ArgumentException("Unsupported normal physical strike");
        return new(mob.Level, strength, weapon.MinPhysical, weapon.MaxPhysical);
    }
}
