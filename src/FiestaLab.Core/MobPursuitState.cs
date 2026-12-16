namespace FiestaLab.Core;

// Raw map coordinates, independent of the synthetic Cell grid and of movement speed.
public readonly record struct PursuitPoint(int X, int Y);
public readonly record struct MobPursuitProfile(int FollowDistance, int WalkChaseDistance,
    int ResetCode, int ReturnCode);
public enum PursuitAction { Idle, AttackInRange, WalkToward, RunToward, ReturnHome, StopChase, Reposition, Wander }
public readonly record struct PursuitDecision(PursuitAction Action, PursuitPoint? Destination, TargetIdentity? Target);

// Decision-only state machine. Host supplies actual position, selected target and weapon range.
// It never writes positions, damage, HP, aggro or another map's state.
public sealed class MobPursuitState
{
    private const int Limit = 1_000_000;
    private readonly int mapId;
    private readonly MobPursuitProfile profile;
    public PursuitPoint Home { get; private set; }
    public PursuitPoint Anchor { get; private set; }
    public bool Returning { get; private set; }

    public MobPursuitState(int mapId, PursuitPoint spawn, MobPursuitProfile profile)
    {
        if (mapId <= 0 || profile.FollowDistance is < 0 or > Limit ||
            profile.WalkChaseDistance is < 0 or > Limit ||
            profile.ResetCode is < 0 or > 1 || profile.ReturnCode is < 0 or > 1)
            throw new ArgumentException("Unsupported pursuit profile");
        Validate(spawn);
        this.mapId = mapId; this.profile = profile;
        Home = Anchor = spawn;
    }
    private static void Validate(PursuitPoint p)
    {
        if (p.X is < -Limit or > Limit || p.Y is < -Limit or > Limit)
            throw new ArgumentException("Invalid world coordinate");
    }
    private static long Dist(PursuitPoint a, PursuitPoint b)
    {
        long dx = (long)a.X - b.X, dy = (long)a.Y - b.Y;
        return dx * dx + dy * dy;
    }
    private static long Sq(int n) => (long)n * n;

    // Called only after a trusted combat event; does not itself add hate.
    public void ObserveHit(PursuitPoint actualPosition)
    {
        Validate(actualPosition);
        if (profile.ResetCode == 0) Anchor = actualPosition;
    }
    public void Respawn(PursuitPoint spawn)
    {
        Validate(spawn); Home = Anchor = spawn; Returning = false;
    }

    // sm_NextPathPoint advances the regen location to the selected node.
    // Keep that anchor independent of the actor's current physical location.
    internal void SetPatrolAnchor(PursuitPoint point)
    {
        Validate(point);Home=Anchor=point;
    }

    // Native MobAction2Region: Return2Regen or establish the current cell as the new regen anchor.
    internal PursuitDecision EndIdleCycle(PursuitPoint position)
    {
        Validate(position);
        if(profile.ReturnCode==1&&position!=Home)
        {
            Anchor=Home;Returning=true;
            return new(PursuitAction.ReturnHome,Home,null);
        }
        if(profile.ReturnCode==0)Home=position;
        Anchor=Home;
        return new(PursuitAction.Idle,null,null);
    }

    public PursuitDecision Decide(PursuitPoint position, TargetCandidate? selected, int attackRange, bool alive = true)
    {
        Validate(position);
        if (attackRange is < 0 or > Limit) throw new ArgumentOutOfRangeException(nameof(attackRange));
        if (!alive) { Returning = false; return new(PursuitAction.Idle, null, null); }
        // Return is a distinct phase. Host updates actual position and reports arrival.
        if (Returning)
        {
            if (position != Home) return new(PursuitAction.ReturnHome, Home, null);
            Returning = false; Anchor = Home;
            return new(PursuitAction.Idle, null, null);
        }
        if (selected is not TargetCandidate c || c.MapId != mapId || !c.Alive || !c.Eligible ||
            c.Id.Handle == 0 || c.Id.Session <= 0)
            return new(PursuitAction.Idle, null, null);
        var target = new PursuitPoint(c.X, c.Y);
        Validate(target);
        long distance = Dist(position, target);
        // Only apply the chase cutoff when pursuit is needed; this is not the full upstream action machine.
        if (distance <= Sq(attackRange)) return new(PursuitAction.AttackInRange, null, c.Id);
        if (profile.FollowDistance > 0 && Dist(position, Anchor) > Sq(profile.FollowDistance))
        {
            if (profile.ReturnCode == 1)
            {
                Anchor = Home; Returning = true;
                return new(PursuitAction.ReturnHome, Home, null);
            }
            Home = Anchor = position;
            return new(PursuitAction.StopChase, null, null);
        }
        bool walk = profile.WalkChaseDistance > 0 && distance <= Sq(profile.WalkChaseDistance);
        return new(walk ? PursuitAction.WalkToward : PursuitAction.RunToward, target, c.Id);
    }
}
