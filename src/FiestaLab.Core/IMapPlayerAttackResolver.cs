namespace FiestaLab.Core;

// Supplied by the authoritative host, never a packet. All timings remain provisional.
public readonly record struct PlayerAttackRules(int Range, int CooldownTenths, int ThreatRatePermille);
public readonly record struct PlayerAttackAttempt(Outcome Outcome, PlayerHitResult? Hit)
{
    // True only on the cycle that commits a skill launch, not its later impact.
    public bool SkillLaunched { get; init; }
}
public interface IMapPlayerAttackResolver
{
    PlayerAttackRules? Rules(TargetIdentity attacker);
    int Calculate(TargetIdentity attacker, int mobId);
}
