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
        ZonePortalSettings settings, int sightRadius, CancellationToken ct, Action<string>? diagnostic = null)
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
            var sight = session.BuildInitialSight(sightRadius, settings.ResolveMapName, settings.Catalog, settings.Mobs, diagnostic);
            foreach (var packet in equipment.Concat(sight).Concat(session.SyncPlayerSight(sightRadius)).Concat(movement).Concat(refresh).Concat(session.SyncOwnedCurse(initial:true)))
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
            npcs, mobs, sightRadius, ct, null, null);

    internal static async ValueTask<bool> ExchangeAsync(FiestaConnection connection,
        WorldSessions.Session session, CombatRoute route, Func<int,string?> resolveMap,
        StarterSkillCatalog skills, Func<InitialItemCell,byte[]?> attributes,
        NpcPortalCatalog npcs, MobCatalog mobs, int sightRadius, CancellationToken ct,
        Action? onDeadlineExpired, Action<string>? diagnostic)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(session);
        bool success = false;
        bool prepared = false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(InitialLoadTimeoutSeconds));
        var token = deadline.Token;
        string phase = "Preparation";
        string reason = "LoadFailed";
        void Report(string message)
        {
            if (diagnostic is null) return;
            try { diagnostic(message); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        try
        {
            Report("ZoneInitialLoad: phase=Preparation; event=Started");
            if (!session.CanBeginInitialLoad(route)) return false;
            token.ThrowIfCancellationRequested();
            // The complete first burst is prepared before any write.
            var burst = session.PrepareInitialZoneBurst(resolveMap, skills, attributes);
            prepared = true;
            phase = "InitialWrite";
            Report("ZoneInitialLoad: phase=InitialWrite; event=Started");
            foreach (var packet in burst)
                await connection.WritePacketAsync(packet, token);
            if (!session.MarkZoneLoadSent(route)) return false;

            phase = "Read";
            FiestaPacket completion;
            for (int count = 0; ; count++)
            {
                if (count >= 64) return false;
                Report("ZoneInitialLoad: phase=Read; event=Waiting");
                completion = await connection.ReadPacketAsync(token);
                Report($"ZoneInitialLoad: phase=Read; event=PacketReceived; opcode=0x{completion.Opcode:X4}; length={completion.Payload.Length}");
                if (completion.Opcode != 0x7C06 || !completion.Payload.IsEmpty) break;
                var character = session.SelectedCharacter();
                if (character is null) return false;
                await connection.WritePacketAsync(WorldCharacterOptions.EncodePrisonInfo(character), token);
            }
            phase = "Finalization";
            Report("ZoneInitialLoad: phase=Finalization; event=Started");
            if (!session.CompleteZoneLoad(completion, out var equipment, out var movement, out var refresh))
                return false;

            var sight = session.BuildInitialSight(sightRadius, resolveMap, npcs, mobs, diagnostic);
            // Only implemented steps; unsupported original post-load packets are not fabricated.
            phase = "FinalWrite";
            Report("ZoneInitialLoad: phase=FinalWrite; event=Started");
            foreach (var packet in equipment.Concat(sight).Concat(session.SyncPlayerSight(sightRadius)).Concat(movement).Concat(refresh).Concat(session.SyncOwnedCurse(initial:true)))
                await connection.WritePacketAsync(packet, token);

            success = true;
            reason = "Completed";
            return true;
        }
        catch (OperationCanceledException)
        {
            if (ct.IsCancellationRequested)
                reason = "Cancelled";
            else if (deadline.IsCancellationRequested)
            {
                reason = "DeadlineExpired";
                // Internal observer only. Preserve the original cancellation and cleanup.
                onDeadlineExpired?.Invoke();
            }
            else reason = "OperationCancelled";
            throw;
        }
        catch (EndOfStreamException) { reason = "PeerClosed"; throw; }
        catch (IOException) { reason = "TransportError"; throw; }
        catch (System.Net.Sockets.SocketException) { reason = "TransportError"; throw; }
        catch { reason = "Error"; throw; }
        finally
        {
            // A partial exchange is not retryable on this connection.
            // Session close/save remains the authenticated host's responsibility.
            try
            {
                if (!success)
                {
                    if (prepared) session.InvalidateInitialLoad(route);
                    connection.Dispose();
                }
            }
            catch { reason = "CleanupError"; throw; }
            finally { Report($"ZoneInitialLoad: phase={phase}; end={reason}"); }
        }
    }
}
