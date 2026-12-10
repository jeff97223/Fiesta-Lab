namespace FiestaLab.ServerHost;

/// <summary>Single-owner monotonic clock. Reading it never advances simulation time.
/// Retains the historical active-gameplay-time policy until a permanent world
/// scheduler is introduced; disconnected time does not consume saved cooldowns.
/// Delayed ticks observe elapsed time, not the number of packet reads.</summary>
public sealed class SerialSimulationClock(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private TimeSpan accumulated;
    private long? started;

    private TimeSpan Elapsed => started is long stamp
        ? accumulated + time.GetElapsedTime(stamp)
        : accumulated;

    public int NowTenths => checked((int)(Elapsed.Ticks / (TimeSpan.TicksPerSecond / 10)));

    public void Resume()
    {
        if (started.HasValue) throw new InvalidOperationException("Simulation clock already running.");
        started = time.GetTimestamp();
    }

    public void Pause()
    {
        if (!started.HasValue) throw new InvalidOperationException("Simulation clock not running.");
        accumulated = Elapsed;
        started = null;
    }
}
