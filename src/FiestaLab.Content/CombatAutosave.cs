using FiestaLab.Core;

namespace FiestaLab.Content;

public readonly record struct AutosaveFailure(int CharacterId, string ErrorType);
public sealed record AutosaveResult(int Examined, int Saved, int Skipped,
    int Pending, IReadOnlyList<AutosaveFailure> Failures);

// Explicit host-driven scheduler; not a background thread. One owner, same world clock.
// Snapshot IDs once per round, then capture current route/state immediately before each save.
public sealed class CombatAutosave
{
    private readonly CatalogCombatWorld world;
    private readonly CombatCharacterSessions sessions;
    private readonly int interval, budget;
    private readonly Queue<int> pending = new();
    private long nextRound;
    private int lastAdvance = -1;
    public int Pending => pending.Count;
    public long NextRound => nextRound;

    public CombatAutosave(CatalogCombatWorld world, ICombatCharacterStore store,
        int intervalTenths, int maxCharactersPerAdvance)
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        ArgumentNullException.ThrowIfNull(store);
        if (intervalTenths <= 0 || maxCharactersPerAdvance <= 0)
            throw new ArgumentOutOfRangeException("Invalid autosave interval or budget");
        interval = intervalTenths; budget = maxCharactersPerAdvance;
        sessions = new(world, store);
        nextRound = (long)world.NowTenths + interval;
    }
    public AutosaveResult Advance()
    {
        int now = world.NowTenths;
        if (now == lastAdvance)
            return new(0, 0, 0, pending.Count, Array.Empty<AutosaveFailure>());
        lastAdvance = now;
        if (pending.Count == 0 && now >= nextRound)
        {
            foreach (int id in world.ConnectedCharacterIds()) pending.Enqueue(id);
            nextRound = (long)now + interval;
        }
        int examined = 0, saved = 0, skipped = 0;
        var failures = new List<AutosaveFailure>();
        while (pending.Count > 0 && examined < budget)
        {
            int id = pending.Dequeue();
            examined++;
            if (world.RouteOf(id) is not CombatRoute route || !world.OwnsCurrentScope(route)) { skipped++; continue; }
            try
            {
                if (sessions.Checkpoint(route) == Outcome.Ok) saved++;
                else skipped++;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            {
                // No destructive logout, no tight retry loop. Retry during the next round.
                failures.Add(new(id, e.GetType().Name));
            }
        }
        return new(examined, saved, skipped, pending.Count, failures.AsReadOnly());
    }
}
