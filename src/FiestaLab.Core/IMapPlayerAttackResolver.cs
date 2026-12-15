namespace FiestaLab.Core;

// Supplied by the authoritative host, never a packet. All timings remain provisional.
public readonly record struct PlayerAttackRules(int Range, int CooldownTenths, int ThreatRatePermille);
public readonly record struct FieldSkillHit(int MobId,PlayerHitResult Hit);
public readonly record struct PlayerAttackAttempt(Outcome Outcome, PlayerHitResult? Hit)
{
    // True only on the cycle that commits a skill launch, not its later impact.
    public bool SkillLaunched { get; init; }
    // Null: not a field impact. Empty: completed field impact with no targets.
    public IReadOnlyList<FieldSkillHit>? FieldHits { get; init; }
}
public interface IMapPlayerAttackResolver
{
    PlayerAttackRules? Rules(TargetIdentity attacker);
    int Calculate(TargetIdentity attacker, int mobId);
}
