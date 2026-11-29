using FiestaLab.Core;
namespace FiestaLab.EmuZone;

// Basic physical hit only. The host must validate the selected attack and supply defence.
// No claim of hit chance, critical, skill, magic or official timing fidelity.
public sealed class EmuZonePhysicalStrike : IMobStrikeDamage
{
    private readonly PhysicalAttackProfile attack;
    private readonly Func<TargetIdentity, PhysicalDefenseProfile> defence;
    private readonly int roll;
    public EmuZonePhysicalStrike(PhysicalAttackProfile attack,
        Func<TargetIdentity, PhysicalDefenseProfile> defence, int rollPermille)
    {
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        this.attack = attack;
        this.defence = defence ?? throw new ArgumentNullException(nameof(defence));
        roll = rollPermille;
    }
    public int Calculate(TargetIdentity victim) => EmuZoneDamage.ResolvePhysical(attack, defence(victim), roll);
}
