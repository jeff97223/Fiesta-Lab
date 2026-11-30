using FiestaLab.Core;
using Fiesta.Emu.Zone.Mob;

namespace FiestaLab.EmuZone;

// Narrow, replaceable bridge to the pinned upstream MobTargetSelector.
// State belongs to the caller. No automatic world scan, damage, pathfinding or threads.
public sealed class EmuZoneTargeting : IMobTargeting
{
    private const int Limit = 1_000_000;
    private readonly bool fastEmptyFrames;
    private static readonly TargetingDecision EmptySupported = new(true, null, Array.Empty<AggroEntry>());
    private static readonly TargetingDecision EmptyUnsupported = new(false, null, Array.Empty<AggroEntry>());

    // Opt-in until paired benchmarks and regression checks validate the shortcut.
    public EmuZoneTargeting(bool fastEmptyFrames = false) => this.fastEmptyFrames = fastEmptyFrames;
    private sealed class ObjectView(ushort handle, int x, int y) : IShineObject
    {
        public ushort Handle => handle;
        public int X => x;
        public int Y => y;
        public bool IsAlive => true;
    }

    private static bool InBounds(int x, int y) => x is >= -Limit and <= Limit && y is >= -Limit and <= Limit;
    public TargetingDecision Select(TargetingFrame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(f.Candidates);
        ArgumentNullException.ThrowIfNull(f.Hate);
        var p = f.Profile;
        int timeout = p.CutTimeoutMs >= 0 ? p.CutTimeoutMs / 1000 * 10 : -1;
        if (f.MapId <= 0 || !InBounds(f.X, f.Y) || f.Facing is < 0 or >= 180 ||
            p.DetectCode < 0 || p.DetectRange is < 0 or > Limit ||
            p.CutDistance is < 0 or > Limit || timeout < 0 ||
            f.NowTenths < 0 || f.NowTenths > int.MaxValue - timeout)
            throw new ArgumentException("Invalid targeting frame");

        // After frame validation, there is nothing to validate in the two empty lists.
        // Pinned selector starts with no hate, and cannot select an absent candidate.
        // Preserve unsupported-policy precedence, including for a dead mob.
        if (fastEmptyFrames && f.Candidates.Count == 0 && f.Hate.Count == 0)
            return p.DetectCode > 2 ? EmptyUnsupported : EmptySupported;

        var byId = new Dictionary<TargetIdentity, ObjectView>();
        var byObject = new Dictionary<IShineObject, TargetIdentity>();
        var handles = new HashSet<ushort>();
        foreach (var c in f.Candidates)
        {
            if (c.MapId != f.MapId) continue;
            if (c.Id.Handle == 0 || c.Id.Session <= 0 || !InBounds(c.X, c.Y) || !handles.Add(c.Id.Handle))
                throw new ArgumentException("Invalid or duplicate local candidate");
            if (!c.Alive || !c.Eligible) continue;
            var view = new ObjectView(c.Id.Handle, c.X, c.Y);
            byId.Add(c.Id, view);
            byObject.Add(view, c.Id);
        }
        var uniqueHate = new HashSet<TargetIdentity>();
        foreach (var e in f.Hate)
            if (e.Id.Handle == 0 || e.Id.Session <= 0 || e.Points <= 0 ||
                e.LastHitTenths < 0 || e.LastHitTenths > f.NowTenths || !uniqueHate.Add(e.Id))
                throw new ArgumentException("Invalid or duplicate hate entry");
        // Only three policies are implemented by this upstream selector. Don't guess 3..5.
        if (p.DetectCode > 2) return new(false, null, Array.AsReadOnly(f.Hate.ToArray()));
        if (!f.Alive) return new(true, null, Array.Empty<AggroEntry>());
        var selector = new MobTargetSelector
        {
            Policy = p.DetectCode switch
            {
                0 => TargetingPolicy.Bout,
                1 => TargetingPolicy.Aggressive,
                _ => TargetingPolicy.NoBrain
            },
            DetectRange = p.DetectRange,
            Facing = f.Facing,
            CutIntervalSquar = (long)p.CutDistance * p.CutDistance,
            CutNonAtTenths = timeout
        };
        var scanner = new ObjectView(0, f.X, f.Y);
        foreach (var e in f.Hate)
            if (byId.TryGetValue(e.Id, out var target))
                selector.mts_AppendAggroPoint(target, e.Points, e.LastHitTenths);
        selector.mts_Routine(scanner, f.NowTenths);
        var chosen = selector.mts_SelectTarget(scanner, byId.Values);
        var retained = selector.AggroList.Select(e => new AggroEntry(
            byObject[e.Object], e.AggroPoint, e.LastHitTenths)).ToArray();
        return new(true, chosen is null ? null : byObject[chosen], Array.AsReadOnly(retained));
    }
}
