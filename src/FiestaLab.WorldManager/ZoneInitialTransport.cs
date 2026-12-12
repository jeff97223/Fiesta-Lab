using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// One already authenticated and admitted Zone connection. The serial host owns the
// session and must close/save it on any failed exchange. No listener or admission path.
public static class ZoneInitialTransport
{
    // Same admitted Zone connection, no repeated login or integrity handshake.
    internal static async ValueTask<bool> ReloadAsync(FiestaConnection connection,
        WorldSessions.Session session, ZonePortalTransition transition,
        ZonePortalSettings settings, int sightRadius, CancellationToken ct)
    {
        bool prepared = false, success = false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        try
        {
            if (!session.PrepareSameZoneReload(transition.Route)) return false;
            prepared = true;
            await connection.WritePacketAsync(transition.Command, token);
            if (!session.MarkZoneLoadSent(transition.Route)) return false;
            var completion = await connection.ReadPacketAsync(token);
            if (!session.CompleteZoneLoad(completion, out var equipment, out var movement, out var refresh))
                return false;
            var sight = session.BuildInitialSight(sightRadius, settings.ResolveMapName, settings.Catalog, settings.Mobs);
            foreach (var packet in equipment.Concat(sight).Concat(movement).Concat(refresh))
                await connection.WritePacketAsync(packet, token);
            success = true;
            return true;
        }
        finally
        {
            if (!success)
            {
                if (prepared) session.InvalidateInitialLoad(transition.Route);
                connection.Dispose();
            }
        }
    }

    internal const int InitialLoadTimeoutSeconds = 15;

    public static ValueTask<bool> ExchangeAsync(FiestaConnection connection,
        WorldSessions.Session session, CombatRoute route, Func<int,string?> resolveMap,
        StarterSkillCatalog skills, Func<InitialItemCell,byte[]?> attributes,
        NpcPortalCatalog npcs, MobCatalog mobs, int sightRadius, CancellationToken ct) =>
        ExchangeAsync(connection, session, route, resolveMap, skills, attributes,
            npcs, mobs, sightRadius, ct, null);

    internal static async ValueTask<bool> ExchangeAsync(FiestaConnection connection,
        WorldSessions.Session session, CombatRoute route, Func<int,string?> resolveMap,
        StarterSkillCatalog skills, Func<InitialItemCell,byte[]?> attributes,
        NpcPortalCatalog npcs, MobCatalog mobs, int sightRadius, CancellationToken ct,
        Action? onDeadlineExpired)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(session);
        bool success = false;
        bool prepared = false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(InitialLoadTimeoutSeconds));
        var token = deadline.Token;
        try
        {
            if (!session.CanBeginInitialLoad(route)) return false;
            token.ThrowIfCancellationRequested();
            // The complete first burst is prepared before any write.
            var burst = session.PrepareInitialZoneBurst(resolveMap, skills, attributes);
            prepared = true;
            foreach (var packet in burst)
                await connection.WritePacketAsync(packet, token);
            if (!session.MarkZoneLoadSent(route)) return false;

            var completion = await connection.ReadPacketAsync(token);
            if (!session.CompleteZoneLoad(completion, out var equipment, out var movement, out var refresh))
                return false;

            var sight = session.BuildInitialSight(sightRadius, resolveMap, npcs, mobs);
            // Only implemented steps; unsupported original post-load packets are not fabricated.
            foreach (var packet in equipment.Concat(sight).Concat(movement).Concat(refresh))
                await connection.WritePacketAsync(packet, token);

            success = true;
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            // Internal observer only. Preserve the original cancellation and cleanup.
            onDeadlineExpired?.Invoke();
            throw;
        }
        finally
        {
            // A partial exchange is not retryable on this connection.
            // Session close/save remains the authenticated host's responsibility.
            if (!success)
            {
                if (prepared) session.InvalidateInitialLoad(route);
                connection.Dispose();
            }
        }
    }
}
