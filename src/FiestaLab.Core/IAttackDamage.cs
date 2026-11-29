namespace FiestaLab.Core;

// Replaceable synchronous module. Must not mutate World or depend on its internals.
// The caller owns HP, cooldown, rewards and state. Zero is valid, negatives are rejected.
public interface IAttackDamage
{
    int Calculate(int attackerId, PlayerState attacker, int defenderId, MobState defender);
}
