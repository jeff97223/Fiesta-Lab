using FiestaLab.Core;
namespace FiestaLab.EmuZone;

// Basic physical hit only. The host must validate the selected attack and supply defence.
// No claim of hit chance, critical, skill, magic or official timing fidelity.
public sealed class EmuZonePhysicalStrike : IMobStrikeDamage
{
    private readonly PhysicalAttackProfile attack;
    private readonly Func<TargetIdentity, PhysicalDefenseProfile> defence;
    private readonly int roll;
    private readonly Func<int>? accuracyRoll;
    public EmuZonePhysicalStrike(PhysicalAttackProfile attack,
        Func<TargetIdentity, PhysicalDefenseProfile> defence, int rollPermille, Func<int>? accuracyRoll=null)
    {
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        this.attack = attack;
        this.defence = defence ?? throw new ArgumentNullException(nameof(defence));
        roll = rollPermille;
        this.accuracyRoll=accuracyRoll;
    }
    public int Calculate(TargetIdentity victim) => accuracyRoll is null ? EmuZoneDamage.ResolvePhysical(attack, defence(victim), roll) :
        EmuZoneDamage.ResolvePhysicalWithAccuracy(attack,defence(victim),accuracyRoll(),accuracyRoll());
}
