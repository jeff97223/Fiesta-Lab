using FiestaLab.Core;

namespace FiestaLab.EmuZone;

// Host supplies authoritative profiles. The optional RNG enables original
// normal accuracy; deterministic already-landed callers remain test fixtures.
public sealed class EmuZonePlayerAttackResolver(
    Func<TargetIdentity, PlayerAttackRules?> rules,
    Func<TargetIdentity, PhysicalAttackProfile> attacks,
    Func<int, PhysicalDefenseProfile> defences,
    int rollPermille, Func<int>? accuracyRoll=null) : IMapPlayerAttackResolver
{
    public PlayerAttackRules? Rules(TargetIdentity attacker) => rules(attacker);
    public int Calculate(TargetIdentity attacker, int mobId) =>
        accuracyRoll is null ? EmuZoneDamage.ResolvePhysical(attacks(attacker), defences(mobId), rollPermille) :
        EmuZoneDamage.ResolvePhysicalWithAccuracy(attacks(attacker),defences(mobId),accuracyRoll(),accuracyRoll());
}
