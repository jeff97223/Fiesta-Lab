using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// One already authenticated and admitted Zone connection. The serial host owns the
// session and must close/save it on any failed exchange. No listener or admission path.
public static class ZoneInitialTransport
{
    private static ValueTask<T> Execute<T>(MapActorRuntime? actors,int mapId,Func<T> operation,CancellationToken ct)
        =>actors is null?ValueTask.FromResult(operation()):actors.InvokeAsync(mapId,operation,ct);

    // Same admitted Zone connection, no repeated login or integrity handshake.
    internal static async ValueTask<bool> ReloadAsync(FiestaConnection connection,
        WorldSessions.Session session, ZonePortalTransition transition,
        ZonePortalSettings settings, int sightRadius, CancellationToken ct, Action<string>? diagnostic = null,
        MapActorRuntime? actors=null)
    {
        bool prepared = false, success = false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        try
        {
            if (!await Execute(actors,transition.Route.MapId,()=>session.PrepareSameZoneReload(transition.Route),token)) return false;
            prepared = true;
            await connection.WritePacketAsync(transition.Command, token);
            if (!await Execute(actors,transition.Route.MapId,()=>session.MarkZoneLoadSent(transition.Route),token)) return false;
            var completion = await connection.ReadPacketAsync(token);
            var packets=await Execute(actors,transition.Route.MapId,()=>
            {
                if(!session.CompleteZoneLoad(completion,out var equipment,out var movement,out var refresh))
                    return null;
                var sight=session.BuildInitialSight(sightRadius,settings.ResolveMapName,settings.Catalog,settings.Mobs,diagnostic);
                return equipment.Concat(sight).Concat(session.SyncPlayerSight(sightRadius)).Concat(movement).Concat(refresh)
                    .Concat(session.SyncOwnedCurse(initial:true)).Concat(session.SyncClassicRide()).ToArray();
            },token);
            if(packets is null)return false;
            foreach(var packet in packets)await connection.WritePacketAsync(packet,token);
            success = true;
            return true;
        }
        finally
        {
            if (!success)
            {
                if (prepared) await Execute(actors,transition.Route.MapId,()=>{session.InvalidateInitialLoad(transition.Route);return true;},CancellationToken.None);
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
        Action? onDeadlineExpired, Action<string>? diagnostic,MapActorRuntime? actors=null)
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
            token.ThrowIfCancellationRequested();
            // The complete first burst is prepared inside the owner, before any write.
            var burst=await Execute(actors,route.MapId,()=>
                session.CanBeginInitialLoad(route)?session.PrepareInitialZoneBurst(resolveMap,skills,attributes):null,token);
            if(burst is null)return false;
            prepared = true;
            phase = "InitialWrite";
            Report("ZoneInitialLoad: phase=InitialWrite; event=Started");
            foreach (var packet in burst)
                await connection.WritePacketAsync(packet, token);
            if (!await Execute(actors,route.MapId,()=>session.MarkZoneLoadSent(route),token)) return false;

            phase = "Read";
            FiestaPacket completion;
            for (int count = 0; ; count++)
            {
                if (count >= 64) return false;
                Report("ZoneInitialLoad: phase=Read; event=Waiting");
                completion = await connection.ReadPacketAsync(token);
                Report($"ZoneInitialLoad: phase=Read; event=PacketReceived; opcode=0x{completion.Opcode:X4}; length={completion.Payload.Length}");
                if (completion.Opcode != 0x7C06 || !completion.Payload.IsEmpty) break;
                var character = await Execute(actors,route.MapId,session.SelectedCharacter,token);
                if (character is null) return false;
                await connection.WritePacketAsync(WorldCharacterOptions.EncodePrisonInfo(character), token);
            }
            phase = "Finalization";
            Report("ZoneInitialLoad: phase=Finalization; event=Started");
            var packets=await Execute(actors,route.MapId,()=>
            {
                if(!session.CompleteZoneLoad(completion,out var equipment,out var movement,out var refresh))
                    return null;
                var sight=session.BuildInitialSight(sightRadius,resolveMap,npcs,mobs,diagnostic);
                return equipment.Concat(sight).Concat(session.SyncPlayerSight(sightRadius)).Concat(movement).Concat(refresh)
                    .Concat(session.SyncOwnedCurse(initial:true)).Concat(session.SyncClassicRide()).ToArray();
            },token);
            if(packets is null)return false;
            phase = "FinalWrite";
            Report("ZoneInitialLoad: phase=FinalWrite; event=Started");
            foreach(var packet in packets)await connection.WritePacketAsync(packet,token);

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
                    if(prepared)await Execute(actors,route.MapId,()=>{session.InvalidateInitialLoad(route);return true;},CancellationToken.None);
                    connection.Dispose();
                }
            }
            catch { reason = "CleanupError"; throw; }
            finally { Report($"ZoneInitialLoad: phase={phase}; end={reason}"); }
        }
    }
}
