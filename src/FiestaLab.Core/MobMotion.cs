namespace FiestaLab.Core;

// Synthetic integer world units per tick, not a conversion of WalkSpeed/RunSpeed from SHN.
public readonly record struct MobStepBudget(int Walk, int Run, int Return);
public interface IMobNavigation
{
    // Must validate the entire segment, including its end. False means no movement this tick.
    bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to);
}
public readonly record struct MobMotionResult(PursuitPoint Position, bool Blocked);
public sealed class MobMotion
{
    private const int Limit = 1_000_000;
    private readonly MobStepBudget budget;
    public MobMotion(MobStepBudget budget)
    {
        if (budget.Walk is < 1 or > Limit || budget.Run < budget.Walk || budget.Run > Limit ||
            budget.Return is < 1 or > Limit) throw new ArgumentException("Invalid step budget");
        this.budget = budget;
    }
    private static void Validate(PursuitPoint p)
    {
        if (p.X is < -Limit or > Limit || p.Y is < -Limit or > Limit)
            throw new ArgumentException("Invalid world coordinate");
    }
    public MobMotionResult Step(int mapId, PursuitPoint from, PursuitDecision decision,
        int attackRange, IMobNavigation navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        Validate(from);
        if (mapId <= 0 || attackRange is < 0 or > Limit) throw new ArgumentException("Invalid motion frame");
        int speed = decision.Action switch
        {
            PursuitAction.WalkToward => budget.Walk,
            PursuitAction.RunToward => budget.Run,
            PursuitAction.ReturnHome => budget.Return,
            _ => 0
        };
        if (speed == 0) return new(from, false);
        var dest = decision.Destination ?? throw new ArgumentException("Movement requires a destination");
        Validate(dest);
        long dx = (long)dest.X - from.X, dy = (long)dest.Y - from.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        int stop = decision.Action == PursuitAction.ReturnHome ? 0 : attackRange;
        if (distance <= stop) return new(from, false);
        // Ceiling avoids stalling just outside an integer radius. Never step past destination.
        double length = Math.Min(Math.Min(speed, distance), Math.Ceiling(distance - stop));
        int sx = (int)(dx * length / distance), sy = (int)(dy * length / distance);
        // Integer truncation can leave both axes zero on a diagonal; progress by one unit.
        if (sx == 0 && sy == 0)
        {
            if (Math.Abs(dx) >= Math.Abs(dy)) sx = Math.Sign(dx);
            else sy = Math.Sign(dy);
        }
        var to = new PursuitPoint(from.X + sx, from.Y + sy);
        return navigation.CanTraverse(mapId, from, to) ? new(to, false) : new(from, true);
    }
}

public readonly record struct MobActorTick(PursuitDecision Decision, PursuitPoint Position, bool Blocked);

// First integrated, single-owner actor slice. Each call is one simulation tick.
// No clock-to-speed conversion, player damage, pathfinding, or WorldDirectory wiring yet.
public sealed class MobActor
{
    private readonly int mapId;
    private readonly MobTargetingProfile targeting;
    private readonly MobAggroState aggro;
    private readonly MobPursuitState pursuit;
    private readonly MobMotion motion;
    private readonly int attackRange;
    private int lastTick = -1;
    public int MapId => mapId;
    public int AttackRange => attackRange;
    public PursuitPoint Position { get; private set; }
    public TargetIdentity? CurrentTarget => aggro.CurrentTarget;
    public bool LastSightQueried => aggro.LastSightQueried;
    internal bool IsQuiescent => aggro.Count == 0 && aggro.CurrentTarget is null && !pursuit.Returning;
    public IReadOnlyList<AggroEntry> Hate => aggro.Snapshot();

    public MobActor(int mapId, PursuitPoint spawn, MobTargetingProfile targeting,
        MobPursuitProfile pursuitProfile, MobStepBudget budget, int attackRange, int initialThreat)
    {
        if (attackRange is < 0 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(attackRange));
        this.mapId = mapId; this.targeting = targeting; this.attackRange = attackRange;
        pursuit = new(mapId, spawn, pursuitProfile);
        aggro = new(mapId, initialThreat);
        motion = new(budget);
        Position = spawn;
    }
    // Trusted host only: caller validates the incoming hit and attacker.
    public void ObserveDamage(TargetIdentity who, int damage, int ratePermille, int nowTenths)
    {
        aggro.RecordDamage(who, damage, ratePermille, nowTenths);
        pursuit.ObserveHit(Position);
    }
    public MobActorTick Tick(MapTargetIndex index, IMobTargeting selector, IMobNavigation navigation,
        int facing, int nowTenths, bool alive = true)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(navigation);
        if (nowTenths <= lastTick) throw new ArgumentException("Only one movement step per increasing tick");
        if (index.MapId != mapId) throw new ArgumentException("Wrong map");
        var target = aggro.Think(index, selector, Position.X, Position.Y, facing, alive, targeting, nowTenths);
        var candidate = target.Target is TargetIdentity id ? index.Find(id) : null;
        var decision = pursuit.Decide(Position, candidate, attackRange, alive);
        var step = motion.Step(mapId, Position, decision, attackRange, navigation);
        Position = step.Position;
        lastTick = nowTenths;
        return new(decision, Position, step.Blocked);
    }
}
