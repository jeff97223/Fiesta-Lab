namespace FiestaLab.Core;

// Legacy fixtures use integer world units per tick. The production profile
// uses original MobInfo WalkSpeed/RunSpeed in world units per second.
public readonly record struct MobStepBudget(int Walk, int Run, int Return)
{
    public bool NativeUnitsPerSecond { get; private init; }

    // MobAction2Region::mab_Think calls mab_RunTo for the return to regen.
    public static MobStepBudget NativeSpeeds(int walk,int run)
    {
        if(walk is <0 or >ushort.MaxValue || run is <0 or >ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(walk),"Invalid native mob speed");
        return new MobStepBudget(walk,run,run){NativeUnitsPerSecond=true};
    }
}
public interface IMobNavigation
{
    // Must validate the entire segment, including its end. False means no movement this tick.
    bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to);
}
// Native server-side dynamic obstacle capability. Not exposed as a client command.
public interface IMapDoorNavigation : IMobNavigation
{
    IReadOnlyList<string> DoorNames {get;}
    bool? DoorOpen(int mapId,string name);
    bool SetDoor(int mapId,string name,bool open);
    void CloseAllDoors(int mapId);
}
// Optional capability: return ordered, traversable waypoints ending at destination, or null.
public interface IMobPathNavigation : IMobNavigation
{
    IReadOnlyList<PursuitPoint>? FindPath(int mapId, PursuitPoint from, PursuitPoint destination);
}
public enum MobPathStatus { Found, InvalidEndpoint, NoRoute, SearchBudgetExhausted, MapBudgetDeferred }
public readonly record struct MobPathSearch(MobPathStatus Status, IReadOnlyList<PursuitPoint>? Path, int Expanded);
public readonly record struct MobPathFrameStats(int Requests, int Searches, int Expanded, int Deferred);
public interface IMobBudgetNavigation : IMobPathNavigation
{
    void BeginFrame(int mapId);
    MobPathFrameStats EndFrame(int mapId);
    MobPathSearch Search(int mapId, PursuitPoint from, PursuitPoint destination);
}
// Optional map-owner identity context; does not alter combat iteration order.
public interface IMobFairBudgetNavigation : IMobBudgetNavigation
{
    void SetActor(int mapId, int mobId);
}
public readonly record struct MobMotionResult(PursuitPoint Position, bool Blocked);
// One collision-validated leg, shared by simulation and all observers.
public readonly record struct MobTravel(PursuitPoint Origin,PursuitPoint Destination,ushort Speed,bool Running);
public sealed class MobMotion
{
    private const int Limit = 1_000_000;
    private readonly MobStepBudget budget;
    private IMobPathNavigation? routeNavigation;
    private int routeMap;
    private PursuitPoint routeGoal;
    private PursuitAction routeAction;
    private TargetIdentity? routeTarget;
    private IReadOnlyList<PursuitPoint>? route;
    private int waypoint, retry;
    private int speedRemainder, previousSpeedRate=1000;
    private PursuitAction previousSpeedAction;
    private const int RetrySteps = 5;
    public bool UsesNativeTravel=>budget.NativeUnitsPerSecond;
    public MobTravel? Travel {get;private set;}
    private PursuitPoint travelGoal,travelLast;
    private int travelStop,travelMap;
    private long travelElapsed;
    private IMobNavigation? travelNavigation;
    private void ClearTravel(){Travel=null;travelElapsed=0;travelNavigation=null;}
    public MobMotion(MobStepBudget budget)
    {
        if (budget.NativeUnitsPerSecond)
        {
            if(budget.Walk is <0 or >ushort.MaxValue || budget.Run is <0 or >ushort.MaxValue ||
                budget.Return!=budget.Run)throw new ArgumentException("Invalid native speed profile");
        }
        else if (budget.Walk is < 1 or > Limit || budget.Run < budget.Walk || budget.Run > Limit ||
            budget.Return is < 1 or > Limit) throw new ArgumentException("Invalid step budget");
        this.budget = budget;
    }
    // Do not resume a cached detour or fractional travel after forced motion.
    public void ResetPath(){route=null;routeNavigation=null;waypoint=retry=speedRemainder=0;previousSpeedRate=1000;ClearTravel();}
    private static void Validate(PursuitPoint p)
    {
        if (p.X is < -Limit or > Limit || p.Y is < -Limit or > Limit)
            throw new ArgumentException("Invalid world coordinate");
    }
    public MobMotionResult Step(int mapId, PursuitPoint from, PursuitDecision decision,
        int attackRange, IMobNavigation navigation, int speedRatePermille=1000,int elapsedMilliseconds=100)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        Validate(from);
        if (mapId <= 0 || attackRange is < 0 or > Limit) throw new ArgumentException("Invalid motion frame");
        if(speedRatePermille<0)throw new ArgumentOutOfRangeException(nameof(speedRatePermille));
        if(elapsedMilliseconds is <0 or >250)throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds));
        int baseSpeed = decision.Action switch
        {
            PursuitAction.WalkToward or PursuitAction.Wander => budget.Walk,
            PursuitAction.RunToward or PursuitAction.Reposition => budget.Run,
            PursuitAction.ReturnHome => budget.Return,
            _ => 0
        };
        if (baseSpeed == 0) { route = null; retry = 0; speedRemainder=0; ClearTravel(); return new(from, false); }
        // Keep fractional units on consecutive steps at the same rate/action.
        // No accumulated movement during idle or after a rate change.
        if(previousSpeedRate!=speedRatePermille||previousSpeedAction!=decision.Action) {speedRemainder=0;ClearTravel();}
        previousSpeedRate=speedRatePermille;previousSpeedAction=decision.Action;
        int speed;
        if(budget.NativeUnitsPerSecond)
        {
            // Zone.c so_WalkSpeed/so_RunSpeed first apply the rate to the
            // original speed. A validated leg advances by elapsed 100ms
            // intervals from its origin, avoiding per-axis truncation drift.
            // Saturate at the positive native short limit instead of wrapping.
            speed=(int)Math.Min(short.MaxValue,(long)baseSpeed*speedRatePermille/1000);
        }
        else
        {
            long scaled=(long)baseSpeed*speedRatePermille+speedRemainder;
            speed=(int)Math.Min(Limit,scaled/1000);
            speedRemainder=(int)(scaled%1000);
        }
        if(speed==0){ClearTravel();return new(from,false);}
        var dest = decision.Destination ?? throw new ArgumentException("Movement requires a destination");
        Validate(dest);
        int stop = decision.Action is PursuitAction.ReturnHome or PursuitAction.Reposition or PursuitAction.Wander ? 0 : attackRange;
        // Native BackStep/AvoidOverlap checks a straight leg, not a detour.
        if (decision.Action is PursuitAction.Reposition or PursuitAction.Wander||navigation is not IMobPathNavigation planner)
        {
            route = null; routeNavigation = null; retry = 0;
            return Move(mapId, from, dest, speed, stop, navigation,elapsedMilliseconds);
        }
        if (!ReferenceEquals(routeNavigation, planner) || routeMap != mapId)
        {
            route = null; retry = 0; routeNavigation = planner; routeMap = mapId;
        }
        if (routeGoal != dest || routeAction != decision.Action || routeTarget != decision.Target)
            route = null;
        routeGoal = dest; routeAction = decision.Action; routeTarget = decision.Target;
        if (retry > 0) retry--;
        long gx = (long)dest.X - from.X, gy = (long)dest.Y - from.Y;
        if (gx * gx + gy * gy <= (long)stop * stop)
        { route = null; ClearTravel(); return new(from, false); }
        if (route is not null)
        {
            while (waypoint < route.Count && from == route[waypoint]) waypoint++;
            if (waypoint < route.Count)
            {
                var step = Move(mapId, from, route[waypoint], speed,
                    waypoint == route.Count - 1 ? stop : 0, navigation,elapsedMilliseconds);
                if (!step.Blocked) return step;
            }
            route = null;
        }
        var direct = Move(mapId, from, dest, speed, stop, navigation,elapsedMilliseconds);
        if (!direct.Blocked || retry > 0) return direct;
        if (planner is IMobBudgetNavigation bounded)
        {
            var result = bounded.Search(mapId, from, dest);
            // Admission deferred: try on the next eligible tick, rather than treating it as a failed route.
            if (result.Status == MobPathStatus.MapBudgetDeferred) return direct;
            route = result.Path;
        }
        else route = planner.FindPath(mapId, from, dest);
        retry = RetrySteps;
        waypoint = 0;
        if (route is null || route.Count == 0 || route[route.Count - 1] != dest)
        { route = null; return direct; }
        while (waypoint < route.Count && from == route[waypoint]) waypoint++;
        if (waypoint == route.Count) { route = null; return direct; }
        var detour = Move(mapId, from, route[waypoint], speed,
            waypoint == route.Count - 1 ? stop : 0, navigation,elapsedMilliseconds);
        if (detour.Blocked) route = null;
        return detour;
    }
    private MobMotionResult Move(int mapId, PursuitPoint from, PursuitPoint dest,
        int speed, int stop, IMobNavigation navigation,int elapsedMilliseconds)
    {
        Validate(dest);
        if(UsesNativeTravel)return MoveNative(mapId,from,dest,(ushort)speed,stop,navigation,elapsedMilliseconds);
        long dx = (long)dest.X - from.X, dy = (long)dest.Y - from.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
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

    private MobMotionResult MoveNative(int mapId,PursuitPoint from,PursuitPoint goal,
        ushort speed,int stop,IMobNavigation navigation,int elapsedMilliseconds)
    {
        bool running=previousSpeedAction is PursuitAction.RunToward or PursuitAction.ReturnHome or PursuitAction.Reposition;
        if(Travel is not {} leg||travelGoal!=goal||travelStop!=stop||travelLast!=from||
            travelMap!=mapId||!ReferenceEquals(travelNavigation,navigation)||leg.Speed!=speed||leg.Running!=running)
        {
            ClearTravel();
            long dx=(long)goal.X-from.X,dy=(long)goal.Y-from.Y;
            double distance=Math.Sqrt(dx*dx+dy*dy);
            if(distance<=stop)return new(from,false);
            double length=Math.Min(distance,Math.Ceiling(distance-stop));
            int x=(int)(dx*length/distance),y=(int)(dy*length/distance);
            if(x==0&&y==0)
            {
                if(Math.Abs(dx)>=Math.Abs(dy))x=Math.Sign(dx);
                else y=Math.Sign(dy);
            }
            // Avoid floating-point truncation just before an exact waypoint.
            var end=length>=distance?goal:new PursuitPoint(from.X+x,from.Y+y);
            // Never announce an unvalidated segment. The existing bounded
            // pathfinder can supply a detour if this direct leg is blocked.
            if(!navigation.CanTraverse(mapId,from,end))return new(from,true);
            leg=new(from,end,speed,running);
            Travel=leg;travelGoal=goal;travelStop=stop;travelMap=mapId;
            travelNavigation=navigation;travelElapsed=0;travelLast=from;
        }
        return AdvanceTravel(mapId,from,navigation,elapsedMilliseconds);
    }

    // Only advance an already validated leg. No targeting or path search in
    // the fine clock, and no movement credit for a stopped/arrived actor.
    public MobMotionResult AdvanceTravel(int mapId,PursuitPoint from,IMobNavigation navigation,int elapsedMilliseconds)
    {
        if(elapsedMilliseconds is <0 or >250)throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds));
        if(Travel is not {} leg)return new(from,false);
        if(travelLast!=from||travelMap!=mapId||!ReferenceEquals(travelNavigation,navigation))
        {ClearTravel();return new(from,true);}
        if(elapsedMilliseconds==0)return new(from,false);
        long vx=(long)leg.Destination.X-leg.Origin.X,vy=(long)leg.Destination.Y-leg.Origin.Y;
        double total=Math.Sqrt(vx*vx+vy*vy);
        travelElapsed+=elapsedMilliseconds;
        double travelled=(double)leg.Speed*travelElapsed/1000;
        var next=travelled>=total?leg.Destination:new PursuitPoint(
            leg.Origin.X+(int)(vx*travelled/total),leg.Origin.Y+(int)(vy*travelled/total));
        if(next!=from&&!navigation.CanTraverse(mapId,from,next)){ClearTravel();return new(from,true);}
        travelLast=next;
        if(next==leg.Destination)ClearTravel();
        return new(next,false);
    }
}

public readonly record struct MobActorTick(PursuitDecision Decision, PursuitPoint Position, bool Blocked);
// Runtime state belongs to this spawn generation, never to its shared definition.
public readonly record struct ActiveMobSlow(int StateIndex,uint Strength,int ReductionPermille,long StartedAt,long ExpiresAt);

// First integrated, single-owner actor slice. Each call is one simulation tick.
// Standalone ticks advance 100ms; live map actors plan native travel without
// advancing it, then use the independent monotonic movement pulse.
public sealed class MobActor
{
    private readonly int mapId;
    private readonly MobTargetingProfile targeting;
    private readonly MobAggroState aggro;
    private readonly MobPursuitState pursuit;
    private readonly MobMotion motion;
    private readonly int attackRange;
    private int lastTick = -1;
    private ActiveMobSlow? slow;
    private int abnormalMoveRate=1000;
    private bool fineMovement,fineForced;
    private int reinforcedElapsed;
    private Func<int,int>? tacticDraw;
    private Func<PursuitPoint,PursuitPoint,bool>? tacticAttackLine;
    private int swingTenths;
    private NativeMobWander? wander;
    // Only explicit native profiles, never NoBrain, are admitted by the content adapter.
    public void ConfigureNativeWander(Func<int,int> draw,Func<PursuitPoint,PursuitPoint,bool> attackLine,int restMilliseconds)
    {
        if(!UsesNativeTravel||targeting.DetectCode is not (0 or 1)||restMilliseconds is <0 or >ushort.MaxValue)
            throw new ArgumentException("Invalid native wander profile");
        wander=new(draw,attackLine,restMilliseconds);
    }
    public void ConfigureNativeRoaming(Func<int,int> draw,Func<PursuitPoint,PursuitPoint,bool> attackLine,
        int number,int distance,int restMilliseconds)
    {
        if(!UsesNativeTravel||targeting.DetectCode is not (0 or 1)||number is <0 or >127||
            distance is <0 or >ushort.MaxValue||restMilliseconds is <0 or >ushort.MaxValue)
            throw new ArgumentException("Invalid native roaming profile");
        wander=new(draw,attackLine,restMilliseconds,number,distance);
    }
    public void ConfigureNativePatrol(NativeMobRoute route,Func<PursuitPoint,PursuitPoint,bool> attackLine,int restMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(route);
        if(!UsesNativeTravel||targeting.DetectCode is not (0 or 1)||restMilliseconds is <0 or >ushort.MaxValue)
            throw new ArgumentException("Invalid native patrol profile");
        wander=new(_=>throw new InvalidOperationException("Patrol must not use random walking"),attackLine,restMilliseconds,route:route);
    }
    private void SuspendWander()
    {
        if(wander?.Goal.HasValue==true)motion.ResetPath();
        wander?.Suspend();
    }
    private void CancelWanderLeg()
    {
        if(wander?.Goal.HasValue==true)motion.ResetPath();
        wander?.CancelLeg();
    }
    private sealed record Retreat(TargetIdentity Target,long Due,PursuitPoint? Goal=null,PursuitPoint? TargetPosition=null);
    private Retreat? retreat;
    public bool HasReposition=>retreat?.Goal.HasValue==true;
    // Opt-in native host policy; the deterministic legacy fixture remains unchanged.
    public void ConfigureNativeReposition(Func<int,int> draw,Func<PursuitPoint,PursuitPoint,bool> attackLine,int swingTimeTenths)
    {
        if(!UsesNativeTravel||swingTimeTenths<0)throw new ArgumentException("Invalid native reposition profile");
        tacticDraw=draw??throw new ArgumentNullException(nameof(draw));
        tacticAttackLine=attackLine??throw new ArgumentNullException(nameof(attackLine));
        swingTenths=swingTimeTenths;
    }
    public void SetNativeSwingTime(int ticks)
    {if(ticks<0)throw new ArgumentOutOfRangeException(nameof(ticks));swingTenths=ticks;}
    private void ClearRetreat(){if(retreat?.Goal.HasValue==true)motion.ResetPath();retreat=null;}
    internal void ObserveNormalSwing(TargetCandidate target,int now,int hitTenths)
    {
        if(tacticDraw is null||retreat is not null||reinforced.HasValue||abnormalMoveRate==0||
            !target.Alive||!target.Eligible||!NativeMobReposition.Eligible(Position,new(target.X,target.Y),attackRange))return;
        if(NativeMobReposition.Draw(tacticDraw,5)!=0)return;
        // The native action follows swing completion. The map drains hits
        // after movement planning, so a hit due at the same tick wins first.
        retreat=new(target.Id,(long)now+Math.Max(swingTenths,hitTenths+1));
    }
    internal void CancelReposition(TargetIdentity target){if(retreat?.Target==target)ClearRetreat();}
    internal bool HasFineTravel=>reinforced.HasValue?fineForced:fineMovement&&motion.Travel.HasValue;
    internal bool AdvanceFineTravel(IMobNavigation navigation,int elapsedMilliseconds)
    {
        if(reinforced is {} plan&&fineForced)
        {
            reinforcedElapsed=(int)Math.Min(plan.DurationMilliseconds,(long)reinforcedElapsed+elapsedMilliseconds);
            var next=plan.PositionAt(plan.StartedAtMilliseconds+reinforcedElapsed);
            if(next!=Position&&!navigation.CanTraverse(mapId,Position,next))
            {CancelReinforcedMovement();return false;}
            Position=next;
            if(reinforcedElapsed>=plan.DurationMilliseconds)CancelReinforcedMovement();
            return reinforced.HasValue;
        }
        if(!fineMovement||motion.Travel is null)return false;
        var result=motion.AdvanceTravel(mapId,Position,navigation,elapsedMilliseconds);
        Position=result.Position;
        if(result.Blocked&&retreat?.Goal.HasValue==true)ClearRetreat();
        if(result.Blocked&&wander?.Goal.HasValue==true)CancelWanderLeg();
        return motion.Travel.HasValue;
    }
    private ReinforcedMovement? reinforced;
    public ReinforcedMovement? ReinforcedAt(long nowMilliseconds)=>reinforced is {} plan&&
        (fineForced||nowMilliseconds<plan.EndMilliseconds)?plan:null;
    public bool BeginReinforcedMovement(ReinforcedMovement plan,bool useFineClock=false)
    {
        if(plan.Origin!=Position||plan.Origin==plan.Destination||plan.Speed==0||
            plan.DurationMilliseconds<=0||plan.StartedAtMilliseconds<(long)lastTick*100)return false;
        ClearRetreat();SuspendWander();reinforced=plan;fineForced=useFineClock;reinforcedElapsed=0;motion.ResetPath();return true;
    }
    public void CancelReinforcedMovement(){ClearRetreat();reinforced=null;fineForced=false;reinforcedElapsed=0;motion.ResetPath();}
    public void SetAbnormalMoveRate(int rate)
    {
        if(rate<0)throw new ArgumentOutOfRangeException(nameof(rate));
        if(rate==0){ClearRetreat();SuspendWander();}
        if(fineMovement&&abnormalMoveRate!=rate)motion.ResetPath();
        abnormalMoveRate=rate;
    }
    // Native ShineMobileObject::so_mobile_GetHPChangeOrder increments a WORD.
    // This counter belongs to the target incarnation, not to any observer.
    private ushort hpOrder;
    internal ushort NextHpOrder()=>hpOrder=unchecked((ushort)(hpOrder+1));
    public int MapId => mapId;
    public int AttackRange => attackRange;
    public bool UsesNativeTravel=>motion.UsesNativeTravel;
    public MobTravel? Travel=>reinforced is null?motion.Travel:null;
    public PursuitPoint Position { get; private set; }
    public TargetIdentity? CurrentTarget => aggro.CurrentTarget;
    public bool LastSightQueried => aggro.LastSightQueried;
    internal bool IsQuiescent => reinforced is null && retreat is null && wander?.Goal is null && aggro.Count == 0 && aggro.CurrentTarget is null && !pursuit.Returning;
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
    public ActiveMobSlow? SlowAt(int nowTenths)=>slow is {} state&&nowTenths<state.ExpiresAt ? state : null;

    // Trusted effect resolver only: resistance/proc and actor liveness are
    // checked by the map before this mutation. Same-index strength policy.
    public bool TryApplySlow(int stateIndex,uint strength,int reductionPermille,int durationTenths,int nowTenths)
    {
        if(stateIndex is <0 or >=0x318||strength is <1 or >39||reductionPermille is <1 or >1000||
            durationTenths<=0||nowTenths<0||nowTenths<lastTick)throw new ArgumentException("Invalid mob slow");
        if(SlowAt(nowTenths) is {} previous &&
            (previous.StateIndex!=stateIndex||previous.Strength>strength))return false;
        if(fineMovement&&slow?.ReductionPermille!=reductionPermille)motion.ResetPath();
        slow=new(stateIndex,strength,reductionPermille,nowTenths,(long)nowTenths+durationTenths);
        return true;
    }

    // Trusted host only: caller validates the incoming hit and attacker.
    // Family list propagation invokes the target selector directly, not DamagedBy.
    // In particular it must not move LastHittedLoc or record actual damage.
    internal void ObserveFamilyThreat(TargetIdentity who,int points,int nowTenths)
    {
        aggro.AddThreat(who,points,nowTenths);
        if(points>0)SuspendWander();
    }
    public void ObserveDamage(TargetIdentity who, int damage, int ratePermille, int nowTenths)
    {
        aggro.RecordDamage(who, damage, ratePermille, nowTenths);
        if(damage>0)SuspendWander();
        pursuit.ObserveHit(Position);
    }
    public MobActorTick Tick(MapTargetIndex index, IMobTargeting selector, IMobNavigation navigation,
        int facing, int nowTenths, bool alive = true,bool useFineMovement=false,MapCombatRoster? liveRoster=null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(navigation);
        if (nowTenths <= lastTick) throw new ArgumentException("Only one movement step per increasing tick");
        if (index.MapId != mapId) throw new ArgumentException("Wrong map");
        fineMovement=useFineMovement&&UsesNativeTravel;
        if(!alive)CancelReinforcedMovement();
        if(reinforced is {} plan)
        {
            if(fineForced)
            {
                lastTick=nowTenths;
                return new(new(PursuitAction.Idle,null,null),Position,false);
            }
            long nowMilliseconds=(long)nowTenths*100;
            var next=plan.PositionAt(nowMilliseconds);
            bool blocked=!navigation.CanTraverse(mapId,Position,next);
            if(!blocked)Position=next;
            if(blocked||nowMilliseconds>=plan.EndMilliseconds)CancelReinforcedMovement();
            lastTick=nowTenths;
            // Do not combine a forced trajectory and an AI step in one tick,
            // or launch a new swing while the actor is being displaced.
            return new(new(PursuitAction.Idle,null,null),Position,blocked);
        }
        var target = aggro.Think(index, selector, Position.X, Position.Y, facing, alive, targeting, nowTenths);
        var candidate = target.Target is TargetIdentity id ? index.Find(id) : null;
        bool wasReturning=pursuit.Returning;
        var decision = pursuit.Decide(Position, candidate, attackRange, alive);
        if(alive&&wasReturning&&!pursuit.Returning)wander?.FinishReturn(nowTenths);
        if(!alive||slow is {} expired&&nowTenths>=expired.ExpiresAt)slow=null;
        int rate=Math.Max(0,abnormalMoveRate-(slow?.ReductionPermille??0));
        if(retreat is {} reserved)
        {
            TargetCandidate? live=liveRoster is null?candidate:liveRoster.Find(reserved.Target);
            if(!alive||rate==0||pursuit.Returning||candidate?.Id!=reserved.Target||
                live is not {Alive:true,Eligible:true} victim)ClearRetreat();
            else if(nowTenths>=reserved.Due)
            {
                var center=new PursuitPoint(victim.X,victim.Y);
                if(reserved.Goal is null)
                {
                    if(NativeMobReposition.Plan(mapId,Position,center,attackRange,navigation,tacticAttackLine!,tacticDraw!) is {} goal)
                        retreat=reserved=reserved with {Goal=goal,TargetPosition=center};
                    else ClearRetreat();
                }
                // Native InChase replans when the target's intended endpoint
                // changes. P1 has the current authoritative target position.
                if(retreat is not null&&reserved.Goal is {} destination&&
                    reserved.TargetPosition==center&&destination!=Position)
                    decision=new(PursuitAction.Reposition,destination,reserved.Target);
                else ClearRetreat();
            }
        }
        // Do not generate idle work on empty sleeping maps or compete with combat/force.
        if(wander is {} idle)
        {
            if(!alive||rate==0||candidate is not null||decision.Action!=PursuitAction.Idle||
                (liveRoster?.Count??index.CandidateCount)==0)SuspendWander();
            else if(!wasReturning)
            {
                var idleGoal=idle.Decide(mapId,Position,pursuit.Home,nowTenths,navigation,out bool endCycle);
                if(idle.PatrolAnchor is {} anchor)pursuit.SetPatrolAnchor(anchor);
                if(idleGoal is {} goal)
                    decision=new(PursuitAction.Wander,goal,null);
                else if(endCycle)
                {
                    decision=pursuit.EndIdleCycle(Position);
                    // No physical return (new anchor or already home): rest now.
                    if(!pursuit.Returning)idle.FinishReturn(nowTenths);
                }
            }
        }
        var step = motion.Step(mapId, Position, decision, attackRange, navigation,rate,fineMovement?0:100);
        Position = step.Position;
        if(decision.Action==PursuitAction.Reposition&&step.Blocked)ClearRetreat();
        if(decision.Action==PursuitAction.Wander&&step.Blocked)CancelWanderLeg();
        lastTick = nowTenths;
        return new(decision, Position, step.Blocked);
    }
}
