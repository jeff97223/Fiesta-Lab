using FiestaLab.Core;

namespace FiestaLab.EmuZone;

// Basic already-landed physical hit only. Host supplies authoritative profile lookups.
// Fixed roll for reproducible integration; no accuracy, criticals or skill timing yet.
public sealed class EmuZonePlayerAttackResolver(
    Func<TargetIdentity, PlayerAttackRules?> rules,
    Func<TargetIdentity, PhysicalAttackProfile> attacks,
    Func<int, PhysicalDefenseProfile> defences,
    int rollPermille) : IMapPlayerAttackResolver
{
    public PlayerAttackRules? Rules(TargetIdentity attacker) => rules(attacker);
    public int Calculate(TargetIdentity attacker, int mobId) =>
        EmuZoneDamage.ResolvePhysical(attacks(attacker), defences(mobId), rollPermille);
}
