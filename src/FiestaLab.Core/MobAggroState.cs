namespace FiestaLab.Core;

// Single owner, one combat lifetime per mob. The caller validates actual hits and eligibility.
// Uses a hate-first selector contract: only seek new sight targets if no valid hate target remains.
public sealed class MobAggroState
{
    private readonly int mapId, acquisitionPoints;
    private readonly List<AggroEntry> hate = new();
    private int lastTime;
    public TargetIdentity? CurrentTarget { get; private set; }
    public bool LastSightQueried { get; private set; }
    internal int Count => hate.Count;
    public IReadOnlyList<AggroEntry> Snapshot() => Array.AsReadOnly(hate.ToArray());

    public MobAggroState(int mapId, int acquisitionPoints)
    {
        if (mapId <= 0 || acquisitionPoints <= 0) throw new ArgumentOutOfRangeException();
        this.mapId = mapId;
        this.acquisitionPoints = acquisitionPoints;
    }

    private void Time(int now)
    {
        if (now < lastTime) throw new ArgumentOutOfRangeException(nameof(now), "Clock must be monotonic");
    }

    private static void Identity(TargetIdentity id)
    {
        if (id.Handle == 0 || id.Session <= 0) throw new ArgumentException("Invalid target identity");
    }

    // 64-bit intermediate, saturating positive total: deliberate protection against legacy overflow.
    // Zero contribution refreshes an existing entry, but does not create a new zero-point target.
    public void RecordDamage(TargetIdentity attacker, int damage, int ratePermille, int nowTenths)
    {
        if (damage < 0 || ratePermille < 0) throw new ArgumentOutOfRangeException();
        long points = (long)damage * ratePermille / 1000;
        AddThreat(attacker, (int)Math.Min(points, int.MaxValue), nowTenths);
    }

    public void AddThreat(TargetIdentity who, int points, int nowTenths)
    {
        Identity(who); Time(nowTenths);
        if (points < 0) throw new ArgumentOutOfRangeException(nameof(points));
        int i = hate.FindIndex(e => e.Id == who);
        if (i >= 0)
            hate[i] = new(who, (int)Math.Min((long)hate[i].Points + points, int.MaxValue), nowTenths);
        else if (points > 0) hate.Add(new(who, points, nowTenths));
        lastTime = nowTenths;
    }

    // Explicit shedding, e.g. AggroInitialize after a landed blow. Not passive time decay.
    // Do not refresh the last incoming threat timestamp; legacy decrease clock behavior is unresolved.
    public void ReduceThreat(TargetIdentity who, int points, int nowTenths)
    {
        Identity(who); Time(nowTenths);
        if (points < 0) throw new ArgumentOutOfRangeException(nameof(points));
        int i = hate.FindIndex(e => e.Id == who);
        if (i >= 0 && points > 0)
        {
            var e = hate[i];
            if (points >= e.Points) hate.RemoveAt(i);
            else hate[i] = e with { Points = e.Points - points };
        }
        lastTime = nowTenths;
    }

    public void Clear(int nowTenths)
    {
        Time(nowTenths);
        hate.Clear(); CurrentTarget = null; LastSightQueried = false;
        lastTime = nowTenths;
    }

    public TargetingDecision Think(MapTargetIndex index, IMobTargeting selector,
        int x, int y, int facing, bool alive, MobTargetingProfile profile, int nowTenths)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(selector);
        Time(nowTenths);
        if (index.MapId != mapId) throw new ArgumentException("Index belongs to another map");
        var frame = index.BuildFrame(x, y, facing, alive, profile, nowTenths, hate, includeSight: false);
        var decision = selector.Select(frame);
        bool sight = false;
        if (alive && decision.Supported && decision.Target is null && profile.DetectCode == 1 && profile.DetectRange > 0)
        {
            sight = true;
            var sightFrame = index.BuildFrame(x, y, facing, alive, profile, nowTenths, decision.RetainedHate);
            decision = selector.Select(sightFrame);
        }
        // The selector is trusted to respect the frame. Commit after both selections succeed.
        var next = alive ? decision.RetainedHate.ToList() : new List<AggroEntry>();
        var chosen = alive && decision.Supported ? decision.Target : null;
        // Upstream analysis establishes initial acquisition adds hate, not its exact amount.
        // An explicit positive seed is supplied by the host, not inferred from game tables.
        if (chosen is TargetIdentity id && !next.Any(e => e.Id == id))
            next.Add(new(id, acquisitionPoints, nowTenths));
        hate.Clear(); hate.AddRange(next);
        CurrentTarget = chosen; LastSightQueried = sight; lastTime = nowTenths;
        return new(decision.Supported, chosen, Snapshot());
    }
}
