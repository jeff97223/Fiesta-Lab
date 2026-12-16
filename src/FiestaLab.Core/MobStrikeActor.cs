namespace FiestaLab.Core;

// Separate prototype roster: not the legacy Cell-based World or persistent character state.
// Single map owner; callers must not mutate during a tick.
public readonly record struct MapPlayerProgress(long Experience, int Items);
public readonly record struct MapPlayerState(int Hp, int MaxHp, MapPlayerProgress Progress,
    bool Eligible, long NextAttack);

public sealed class MapCombatRoster
{
    private const int ItemCapacity = 10; // Synthetic inventory capacity, not Fiesta's real inventory.
    private readonly record struct Entry(TargetCandidate Candidate, int Hp, int MaxHp, MapPlayerProgress Progress)
    {
        public long NextAttack { get; init; }
        public long Admission { get; init; }
    }
    private readonly Dictionary<TargetIdentity, Entry> players = new();
    private readonly HashSet<ushort> handles = new();
    private long nextAdmission;
    public int MapId { get; }
    public int Count => players.Count;
    public MapCombatRoster(int mapId)
    {
        if (mapId <= 0) throw new ArgumentOutOfRangeException(nameof(mapId));
        MapId = mapId;
    }
    private static void ValidatePoint(int x, int y)
    {
        if (x is < -1_000_000 or > 1_000_000 || y is < -1_000_000 or > 1_000_000)
            throw new ArgumentException("Invalid coordinate");
    }
    public void Add(TargetIdentity id, int x, int y, int maxHp, long initialExperience = 0, int initialItems = 0)
    {
        ValidatePoint(x, y);
        if (id.Handle == 0 || id.Session <= 0 || maxHp <= 0 || initialExperience < 0 ||
            initialItems is < 0 or > ItemCapacity || !handles.Add(id.Handle))
            throw new ArgumentException("Invalid or duplicate combat player");
        players.Add(id, new(new(id, MapId, x, y, true, true), maxHp, maxHp, new(initialExperience, initialItems)) { Admission = checked(++nextAdmission) });
    }
    public MapPlayerState Capture(TargetIdentity id)
    {
        var p = players[id];
        return new(p.Hp, p.MaxHp, p.Progress, p.Candidate.Eligible, p.NextAttack);
    }

    // Trusted owner only; deadline is absolute in the shared world clock.
    public Outcome AcceptTransfer(TargetIdentity id, PursuitPoint arrival, MapPlayerState state)
    {
        if (id.Handle == 0 || id.Session <= 0 || state.MaxHp <= 0 ||
            state.Hp < 0 || state.Hp > state.MaxHp || state.Progress.Experience < 0 ||
            state.Progress.Items is < 0 or > ItemCapacity || state.NextAttack < 0 ||
            handles.Contains(id.Handle))
            return Outcome.Invalid;
        if (arrival.X is < -1_000_000 or > 1_000_000 || arrival.Y is < -1_000_000 or > 1_000_000)
            return Outcome.Blocked;
        players.Add(id, new(new(id, MapId, arrival.X, arrival.Y, state.Hp > 0, state.Eligible),
            state.Hp, state.MaxHp, state.Progress) { NextAttack = state.NextAttack, Admission = checked(++nextAdmission) });
        handles.Add(id.Handle);
        return Outcome.Ok;
    }

    // Same-map resurrection replaces the admission and identity atomically.
    // Previous committed swings cannot hit the new life.
    public Outcome Revive(TargetIdentity old,TargetIdentity next,PursuitPoint arrival,int hp)
    {
        if(!players.TryGetValue(old,out var entry)) return Outcome.Missing;
        if(entry.Hp!=0 || hp<=0 || hp>entry.MaxHp || next.Handle!=old.Handle ||
            next.Session<=old.Session || players.ContainsKey(next)) return Outcome.Invalid;
        ValidatePoint(arrival.X,arrival.Y);
        var fresh=entry with { Candidate=entry.Candidate with { Id=next,X=arrival.X,Y=arrival.Y,Alive=true },
            Hp=hp,Admission=checked(++nextAdmission) };
        players.Remove(old);
        players.Add(next,fresh);
        return Outcome.Ok;
    }

    public bool Remove(TargetIdentity id)
    {
        if (!players.Remove(id)) return false;
        handles.Remove(id.Handle);
        return true;
    }
    public void Move(TargetIdentity id, int x, int y)
    {
        ValidatePoint(x, y);
        var p = players[id];
        players[id] = p with { Candidate = p.Candidate with { X = x, Y = y } };
    }
    public void SetEligible(TargetIdentity id, bool eligible)
    {
        var p = players[id];
        players[id] = p with { Candidate = p.Candidate with { Eligible = eligible } };
    }
    internal long Admission(TargetIdentity id) => players[id].Admission;
    // Trusted progression owner: change the maximum without inventing a heal.
    public void SetMaximumHealth(TargetIdentity id, int maximum)
    {
        if (maximum <= 0) throw new ArgumentOutOfRangeException(nameof(maximum));
        var p = players[id];
        int hp = Math.Min(p.Hp, maximum);
        players[id] = p with { MaxHp = maximum, Hp = hp, Candidate = p.Candidate with { Alive = hp > 0 } };
    }
    // A planned consumable can change the maximum multiple times within
    // its ordered effects. Publish the exact validated final pair without
    // exposing intermediate clamps or reviving an actor.
    public void SetLivingHealthAndMaximum(TargetIdentity id,int hp,int maximum)
    {
        var p=players[id];
        if(!p.Candidate.Alive||!p.Candidate.Eligible||hp<=0||hp>maximum)
            throw new InvalidOperationException("Invalid planned living resources");
        players[id]=p with {Hp=hp,MaxHp=maximum};
    }
    // Trusted serial recovery only: never revive or change eligibility/admission.
    public void RestoreLivingHealth(TargetIdentity id,int hp)
    {
        var p=players[id];
        if(!p.Candidate.Alive || !p.Candidate.Eligible || hp<p.Hp || hp>p.MaxHp)
            throw new InvalidOperationException("Invalid living recovery");
        players[id]=p with {Hp=hp};
    }
    public int ApplyNonlethalPeriodicDamage(TargetIdentity id,int damage)
    {
        var p=players[id];if(!p.Candidate.Alive||!p.Candidate.Eligible||damage<=0)return 0;
        int applied=Math.Min(damage,p.Hp-1);players[id]=p with {Hp=p.Hp-applied};return applied;
    }
    public int Hp(TargetIdentity id) => players[id].Hp;
    public MapPlayerProgress Progress(TargetIdentity id) => players[id].Progress;
    internal long NextAttack(TargetIdentity id) => players[id].NextAttack;
    internal void SetNextAttack(TargetIdentity id, long time)
    {
        players[id] = players[id] with { NextAttack = time };
    }
    internal void SetExperience(TargetIdentity id, long value)
    {
        var p = players[id];
        players[id] = p with { Progress = p.Progress with { Experience = value } };
    }
    internal bool CollectToken(TargetIdentity id)
    {
        var p = players[id];
        if (p.Progress.Items >= ItemCapacity) return false;
        players[id] = p with { Progress = p.Progress with { Items = p.Progress.Items + 1 } };
        return true;
    }
    public TargetCandidate? Find(TargetIdentity id) =>
        players.TryGetValue(id, out var p) ? p.Candidate : null;
    public MapTargetIndex BuildIndex(int bucketSize) => new(MapId, bucketSize, players.Values.Select(p => p.Candidate));
    internal int ApplyDamage(TargetIdentity id, int damage)
    {
        if (damage < 0) throw new ArgumentOutOfRangeException(nameof(damage));
        var p = players[id];
        if (!p.Candidate.Alive || !p.Candidate.Eligible) throw new InvalidOperationException("Invalid victim");
        int applied = Math.Min(damage, p.Hp), hp = p.Hp - applied;
        players[id] = p with { Candidate = p.Candidate with { Alive = hp > 0 }, Hp = hp };
        return applied;
    }
}

public readonly record struct MobStrikeResolution(int Damage,bool ShieldBlocked=false);

public interface IMobStrikeDamage
{
    int Calculate(TargetIdentity victim);
    // Legacy calculators retain their damage-only contract. New calculators
    // return an immutable resolution so a queued block cannot become a miss.
    MobStrikeResolution Resolve(TargetIdentity victim)=>new(Calculate(victim));
    // Invoked only for an authoritative, resolved attempt, after HP mutation.
    // Zero damage can be a miss; the native status roll also follows misses.
    void AfterImpact(TargetIdentity victim,int nowTenths,int appliedDamage,bool survived) { }
}
public readonly record struct MobStrikeTiming(int WindupTenths, int PeriodTenths)
{
    // Fixed windup and positive cadence imply at most ceil(windup/period)
    // outstanding attacks when due impacts are drained before new launches.
    public const int MaxQueuedImpacts = 64;
    public bool SupportsQueuedImpacts => WindupTenths >= 0 && PeriodTenths > 0 &&
        (long)WindupTenths <= (long)PeriodTenths * MaxQueuedImpacts;
}
public enum MobImpactPolicy { Revalidate, Committed, QueuedCommitted }
public enum MobStrikeEvent { None, Started, Impact, Cancelled }
public readonly record struct MobStrikeOutcome(MobStrikeEvent Event, TargetIdentity Victim, int AppliedDamage)
{
    public bool ShieldBlocked { get; init; }
}
public readonly record struct MobStrikeTick(MobActorTick Motion, MobStrikeEvent Event, TargetIdentity? Victim, int AppliedDamage)
{
    // In queued mode the legacy scalar fields describe the first event only.
    // Consumers of queued mode must read all ordered outcomes, not sum both representations.
    public IReadOnlyList<MobStrikeOutcome> Events { get; init; } = Array.Empty<MobStrikeOutcome>();
    public bool ShieldBlocked { get; init; }
}

// Legacy policies use one pending strike; queued mode supports overlapping committed swings.
// A shared spatial snapshot may be stale after another mob kills a player: always check live roster before impact.
// Timing and visibility are provisional host-supplied policy, not reconstructed NA2016 rules.
public sealed class MobStrikeActor
{
    private readonly MobActor actor;
    private MobStrikeTiming timing;
    private readonly IMobStrikeDamage damage;
    private TargetIdentity? pending;
    private long due, nextStart, pendingAdmission;
    private MobStrikeResolution pendingDamage;
    private readonly MobImpactPolicy impactPolicy;
    private readonly record struct QueuedHit(TargetIdentity Victim, long Admission, long Due, MobStrikeResolution Resolution);
    private PriorityQueue<QueuedHit,(long Due,long LaunchOrder)>? queued;
    private long launchOrder;
    private bool attackRestricted;
    public void SetAttackRestricted(bool restricted)=>attackRestricted=restricted;
    public int PendingCount => impactPolicy == MobImpactPolicy.QueuedCommitted ? queued?.Count ?? 0 : pending is null ? 0 : 1;
    internal bool IsQuiescent => PendingCount == 0 && actor.IsQuiescent;
    public MobStrikeActor(MobActor actor, MobStrikeTiming timing, IMobStrikeDamage damage, MobImpactPolicy impactPolicy = MobImpactPolicy.Revalidate)
    {
        this.actor = actor ?? throw new ArgumentNullException(nameof(actor));
        this.damage = damage ?? throw new ArgumentNullException(nameof(damage));
        if (!Enum.IsDefined(impactPolicy)) throw new ArgumentOutOfRangeException(nameof(impactPolicy));
        this.impactPolicy = impactPolicy;
        SetTiming(timing);
    }

    // Only future launches read this timing. Do not recalculate already
    // committed due times or the attack deadline reserved at their launch.
    public void SetTiming(MobStrikeTiming next)
    {
        if (impactPolicy == MobImpactPolicy.QueuedCommitted
            ? !next.SupportsQueuedImpacts
            : next.WindupTenths < 0 || next.PeriodTenths <= next.WindupTenths)
            throw new ArgumentException("Invalid strike timing");
        timing=next;
    }

    public MobStrikeTick Tick(MapCombatRoster roster, MapTargetIndex index, IMobTargeting selector,
        IMobNavigation navigation, Func<int, PursuitPoint, PursuitPoint, bool> visible,
        int facing, int nowTenths, bool alive = true,bool fineMobMovement=false)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(visible);
        if (roster.MapId != actor.MapId || index.MapId != actor.MapId || nowTenths < 0)
            throw new ArgumentException("Invalid strike frame");
        var motion = actor.Tick(index, selector, navigation, facing, nowTenths, alive,fineMobMovement,roster);
        bool CanHit(TargetIdentity id)
        {
            if (!alive || attackRestricted || motion.Decision.Action != PursuitAction.AttackInRange || motion.Decision.Target != id ||
                roster.Find(id) is not TargetCandidate c || !c.Alive || !c.Eligible) return false;
            long dx = (long)c.X - motion.Position.X, dy = (long)c.Y - motion.Position.Y;
            return dx * dx + dy * dy <= (long)actor.AttackRange * actor.AttackRange &&
                visible(roster.MapId, motion.Position, new(c.X, c.Y));
        }
        if (impactPolicy == MobImpactPolicy.QueuedCommitted)
            return TickQueued(roster, motion, CanHit, nowTenths, alive);

        MobStrikeTick Impact(TargetIdentity id)
        {
            // Consume the attempt before calling the trusted calculator. No automatic retry on exception.
            pending = null;
            var value = impactPolicy == MobImpactPolicy.Committed ? pendingDamage : Resolve(id);
            int applied = ApplyImpact(roster,id,value.Damage,nowTenths);
            return new MobStrikeTick(motion,MobStrikeEvent.Impact,id,applied){ShieldBlocked=value.ShieldBlocked};
        }
        if (pending is TargetIdentity victim)
        {
            // A committed swing retains its original victim and resolved damage. Do not
            // hit an entity that left/re-entered this map, even with the same session ID.
            bool valid = impactPolicy == MobImpactPolicy.Committed
                ? alive && roster.Find(victim) is TargetCandidate current && current.Alive && current.Eligible && roster.Admission(victim) == pendingAdmission
                : CanHit(victim);
            if (!valid)
            {
                pending = null;
                actor.CancelReposition(victim);
                return new(motion, MobStrikeEvent.Cancelled, victim, 0);
            }
            return nowTenths >= due ? Impact(victim) : new(motion, MobStrikeEvent.None, victim, 0);
        }
        if (nowTenths < nextStart || motion.Decision.Target is not TargetIdentity id || !CanHit(id))
            return new(motion, MobStrikeEvent.None, null, 0);
        if (impactPolicy == MobImpactPolicy.Committed)
        {
            pendingDamage = Resolve(id);
            pendingAdmission = roster.Admission(id);
        }
        if(roster.Find(id) is {} normalVictim)actor.ObserveNormalSwing(normalVictim,nowTenths,timing.WindupTenths);
        pending = id;
        due = (long)nowTenths + timing.WindupTenths;
        nextStart = (long)nowTenths + timing.PeriodTenths;
        return timing.WindupTenths == 0 ? Impact(id) : new(motion, MobStrikeEvent.Started, id, 0);
    }
    private MobStrikeResolution Resolve(TargetIdentity victim)
    {
        var value=damage.Resolve(victim);
        if(value.Damage<0||value.ShieldBlocked&&value.Damage!=0)
            throw new InvalidOperationException("Invalid strike resolution");
        return value;
    }
    private int ApplyImpact(MapCombatRoster roster,TargetIdentity victim,int value,int nowTenths)
    {
        int applied=roster.ApplyDamage(victim,value);
        damage.AfterImpact(victim,nowTenths,applied,roster.Hp(victim)>0);
        return applied;
    }

    private MobStrikeTick TickQueued(MapCombatRoster roster, MobActorTick motion,
        Func<TargetIdentity,bool> canLaunch, int nowTenths, bool alive)
    {
        List<MobStrikeOutcome>? events = null;
        void Record(MobStrikeEvent kind,TargetIdentity id,int value=0,bool shieldBlocked=false)
            => (events ??= new()).Add(new MobStrikeOutcome(kind,id,value){ShieldBlocked=shieldBlocked});
        // A later swing can land before an older one after a timing change.
        // Drain by original due time, then launch order for equal deadlines.
        // On death discard even not-yet-due hits (local conservative policy).
        // Other victim validity is evaluated at impact, including the map admission token.
        while (queued is not null && queued.TryPeek(out var hit,out _) && (!alive || hit.Due <= nowTenths))
        {
            queued.Dequeue();
            if (!alive || roster.Find(hit.Victim) is not TargetCandidate current ||
                !current.Alive || !current.Eligible || roster.Admission(hit.Victim) != hit.Admission)
            {actor.CancelReposition(hit.Victim);Record(MobStrikeEvent.Cancelled, hit.Victim);}
            else
                Record(MobStrikeEvent.Impact,hit.Victim,ApplyImpact(roster,hit.Victim,hit.Resolution.Damage,nowTenths),hit.Resolution.ShieldBlocked);
        }
        // At most one new swing per tick: never synthesize missed launches after a clock gap.
        // Due impacts precede the new launch, which rechecks the live roster after lethal hits.
        // A timing transition may temporarily combine older long windups
        // with a shorter cadence. Defer a new queued launch at capacity.
        if (alive && nowTenths >= nextStart &&
            (timing.WindupTenths==0||(queued?.Count??0)<MobStrikeTiming.MaxQueuedImpacts) &&
            motion.Decision.Target is TargetIdentity id && canLaunch(id))
        {
            var value=Resolve(id);
            if(roster.Find(id) is {} normalVictim)actor.ObserveNormalSwing(normalVictim,nowTenths,timing.WindupTenths);
            nextStart = (long)nowTenths + timing.PeriodTenths;
            if (timing.WindupTenths == 0)
                Record(MobStrikeEvent.Impact,id,ApplyImpact(roster,id,value.Damage,nowTenths),value.ShieldBlocked);
            else
            {
                long deadline=(long)nowTenths+timing.WindupTenths;
                (queued ??= new()).Enqueue(new(id,roster.Admission(id),deadline,value),
                    (deadline,checked(++launchOrder)));
                Record(MobStrikeEvent.Started,id);
            }
        }
        if (events is null) return new(motion,MobStrikeEvent.None,null,0);
        var first = events[0];
        return new(motion,first.Event,first.Victim,first.AppliedDamage) { Events = events.AsReadOnly(),ShieldBlocked=first.ShieldBlocked };
    }

}
