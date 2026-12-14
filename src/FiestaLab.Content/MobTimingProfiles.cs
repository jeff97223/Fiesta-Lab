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
        return ComputeNormal(weapon,0,attackSpeedRate);
    }

    public static MobAttackTiming ComputeNormalMagical(MobAttackDefinition weapon, int attackSpeedRate = 1000)
        => ComputeNormal(weapon,1,attackSpeedRate);

    private static MobAttackTiming ComputeNormal(MobAttackDefinition weapon,int hitType,int attackSpeedRate)
    {
        ArgumentNullException.ThrowIfNull(weapon);
        if (weapon.Index != 0 || weapon.Skill != "-" || weapon.HitType != hitType ||
            weapon.Issues != WeaponIssue.None || attackSpeedRate is < 0 or > 10000 ||
            weapon.AttackSpeed > ushort.MaxValue || weapon.AttackDelay > ushort.MaxValue ||
            weapon.SwingTime > ushort.MaxValue || weapon.HitTime > ushort.MaxValue)
            throw new ArgumentException("Unsupported normal attack timing profile");
        var upstream = new MobWeapon(weapon.MobId, weapon.MobName, weapon.Skill,
            weapon.AttackSpeed, weapon.AttackDelay, weapon.SwingTime, weapon.HitTime,
            weapon.MinPhysical, weapon.MaxPhysical, weapon.PhysicalHit,
            weapon.MinMagical, weapon.MaxMagical, weapon.MagicalHit,
            weapon.Range, hitType==0 ? HitType.Physical : HitType.Magical, weapon.BlastRate,
            weapon.StatusStrength, weapon.StatusRate, weapon.AggroInitialize);
        return MobAttackTimingCalculator.Compute(upstream, attackSpeedRate, castTimeMs: 0);
    }

    // Legacy policies require strictly separated swings; queued mode supports overlap.
    // Do not silently clamp or substitute a synthetic period.
    public static MobStrikeTiming Create(MobAttackDefinition weapon, int attackSpeedRate = 1000, bool allowOverlappingImpacts = false)
    {
        return ToStrikeTiming(ComputeNormalPhysical(weapon,attackSpeedRate),allowOverlappingImpacts);
    }

    public static MobStrikeTiming CreateMagical(MobAttackDefinition weapon,int attackSpeedRate=1000,bool allowOverlappingImpacts=false)
        => ToStrikeTiming(ComputeNormalMagical(weapon,attackSpeedRate),allowOverlappingImpacts);

    private static MobStrikeTiming ToStrikeTiming(MobAttackTiming t,bool allowOverlappingImpacts)
    {
        var timing = new MobStrikeTiming(t.HitTenths, t.IntervalTenths);
        if (allowOverlappingImpacts ? !timing.SupportsQueuedImpacts :
            t.HitTenths < 0 || t.IntervalTenths <= t.HitTenths)
            throw new ArgumentException("Normal timing cannot be represented by the selected strike policy");
        return timing;
    }
}
