using FiestaLab.Core;

namespace FiestaLab.ServerHost;

/// <summary>One serial simulation owner shared by admitted gameplay sessions.
/// No background timer, locks, sockets or task-per-player world mutation.
/// All methods (including lease disposal) must execute on that same owner.
/// Keeps the existing active-gameplay-time policy until a permanent-world
/// clock is explicitly selected.</summary>
public sealed class SharedSimulationScheduler
{
    private readonly SerialSimulationClock clock;
    private readonly Func<int,IReadOnlyList<MapCombatTick>> advance;
    private int active;
    private bool advancing, faulted;

    public SharedSimulationScheduler(Func<int,IReadOnlyList<MapCombatTick>> advance,
        TimeProvider? timeProvider=null,int previousWorldTick=-1)
    {
        ArgumentNullException.ThrowIfNull(advance);
        if(previousWorldTick < -1) throw new ArgumentOutOfRangeException(nameof(previousWorldTick));
        this.advance=advance;
        clock=new SerialSimulationClock(timeProvider);
        // A newly constructed scheduler can attach to an already advanced world.
        // Its elapsed clock starts at zero relative to that existing tick.
        origin=Math.Max(0,previousWorldTick);
        LastTick=previousWorldTick;
    }

    private readonly int origin;
    public int NowTenths=>checked(origin+clock.NowTenths);
    public int ActiveSessions=>active;
    public int LastTick {get;private set;}
    public IReadOnlyList<MapCombatTick> Frames {get;private set;}=Array.Empty<MapCombatTick>();
    public bool Faulted=>faulted;

    public IDisposable EnterGameplay()
    {
        EnsureAvailable();
        if(active==0)clock.Resume();
        active=checked(active+1);
        return new Lease(this);
    }

    // One global tick for a given elapsed deadline. Repeated polls by
    // different sessions do not replay AI, expiration, or combat.
    public bool TryAdvance()=>TryAdvance(NowTenths);

    // The dispatcher may already have sampled its deadline for the
    // session actions. Advance exactly that sample, not a second read.
    public bool TryAdvance(int now)
    {
        EnsureAvailable();
        if(now<0 || now>NowTenths)throw new ArgumentOutOfRangeException(nameof(now));
        if(active==0 || now<=LastTick)return false;
        advancing=true;
        try
        {
            var frames=advance(now) ?? throw new InvalidOperationException("Missing world frame");
            Frames=Array.AsReadOnly(frames.ToArray());
            LastTick=now;
            return true;
        }
        catch
        {
            // World.Tick may have mutated state before throwing. Never replay
            // that deadline blindly, even if another session polls it.
            faulted=true;
            throw;
        }
        finally {advancing=false;}
    }

    private void EnsureAvailable()
    {
        if(faulted || advancing)throw new InvalidOperationException("Simulation owner unavailable");
    }

    private void LeaveGameplay()
    {
        if(advancing)throw new InvalidOperationException("Cannot release during a tick");
        if(active<=0)throw new InvalidOperationException("Unbalanced simulation lease");
        if(--active==0)clock.Pause();
    }

    private sealed class Lease(SharedSimulationScheduler owner):IDisposable
    {
        private bool disposed;
        public void Dispose()
        {
            if(disposed)return;
            owner.LeaveGameplay();
            disposed=true;
        }
    }
}
