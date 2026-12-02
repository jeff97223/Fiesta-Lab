using Fiesta.Emu.Zone.Data;
using Fiesta.Emu.Zone.Mob;
using FiestaLab.Core;

namespace FiestaLab.Content;

// The pinned upstream calculator reconstructs the normal attack timing block.
// This adapter does not change hit resolution, targeting or the pending-hit policy.
public static class MobTimingProfiles
{
    public static MobAttackTiming ComputeNormalPhysical(MobAttackDefinition weapon, int attackSpeedRate = 1000)
    {
        ArgumentNullException.ThrowIfNull(weapon);
        if (weapon.Index != 0 || weapon.Skill != "-" || weapon.HitType != 0 ||
            weapon.Issues != WeaponIssue.None || attackSpeedRate is < 0 or > 10000 ||
            weapon.AttackSpeed > ushort.MaxValue || weapon.AttackDelay > ushort.MaxValue ||
            weapon.SwingTime > ushort.MaxValue || weapon.HitTime > ushort.MaxValue)
            throw new ArgumentException("Unsupported normal physical timing profile");
        var upstream = new MobWeapon(weapon.MobId, weapon.MobName, weapon.Skill,
            weapon.AttackSpeed, weapon.AttackDelay, weapon.SwingTime, weapon.HitTime,
            weapon.MinPhysical, weapon.MaxPhysical, weapon.PhysicalHit,
            weapon.MinMagical, weapon.MaxMagical, weapon.MagicalHit,
            weapon.Range, HitType.Physical, weapon.BlastRate,
            weapon.StatusStrength, weapon.StatusRate, weapon.AggroInitialize);
        return MobAttackTimingCalculator.Compute(upstream, attackSpeedRate, castTimeMs: 0);
    }

    // Legacy policies require strictly separated swings; queued mode supports overlap.
    // Do not silently clamp or substitute a synthetic period.
    public static MobStrikeTiming Create(MobAttackDefinition weapon, int attackSpeedRate = 1000, bool allowOverlappingImpacts = false)
    {
        var t = ComputeNormalPhysical(weapon, attackSpeedRate);
        var timing = new MobStrikeTiming(t.HitTenths, t.IntervalTenths);
        if (allowOverlappingImpacts ? !timing.SupportsQueuedImpacts :
            t.HitTenths < 0 || t.IntervalTenths <= t.HitTenths)
            throw new ArgumentException("Normal timing cannot be represented by the selected strike policy");
        return timing;
    }
}
