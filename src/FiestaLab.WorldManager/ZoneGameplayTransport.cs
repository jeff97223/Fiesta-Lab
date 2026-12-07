using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public enum GameplayTransportEnd
{
    ConnectionClosed, Cancelled, UnsupportedWorldPacket, UnsupportedZonePacket,
    InvalidZoneCommand, ZoneNotLoaded
}

public sealed record GameplayTransportResult(GameplayTransportEnd End, ushort? Opcode = null);

/// <summary>Initial serial gameplay dispatcher for an already admitted, loaded session.
/// Both connection lifetimes and persistence remain owned by GameSessionHost.
/// No admission, authentication or additional combat rules are implemented here.</summary>
public static class ZoneGameplayTransport
{
    public static async Task<GameplayTransportResult> RunAsync(
        FiestaConnection world, FiestaConnection zone, WorldSessions.Session session,
        int sightRadius, ushort attackSpeedMs, Func<int> serverNowTenths,
        Action<int> advanceWorld, CancellationToken ct, ZonePortalSettings? portalSettings = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(serverNowTenths);
        ArgumentNullException.ThrowIfNull(advanceWorld);
        if (sightRadius <= 0 || attackSpeedMs == 0) throw new ArgumentOutOfRangeException(nameof(sightRadius));
        if (!session.IsZoneLoaded) return new(GameplayTransportEnd.ZoneNotLoaded);

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = lifetime.Token;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        var movement = new ZoneMovementTransport(session);
        var portals = portalSettings is null ? null : new ZonePortalTransport(session, portalSettings);
        int lastTick = -1;
        Task<FiestaPacket>? worldRead = null, zoneRead = null;
        Task<bool>? tick = null;
        try
        {
            worldRead = world.ReadPacketAsync(token).AsTask();
            zoneRead = zone.ReadPacketAsync(token).AsTask();
            tick = timer.WaitForNextTickAsync(token).AsTask();
            while (session.IsZoneLoaded)
            {
                await Task.WhenAny(worldRead, zoneRead, tick);
                token.ThrowIfCancellationRequested();

                // All session state and outgoing packets are handled by this serial owner.
                // World remains monitored; no invented response for an unimplemented message.
                if (worldRead.IsCompleted)
                {
                    var packet = await worldRead;
                    return new(GameplayTransportEnd.UnsupportedWorldPacket, packet.Opcode);
                }
                if (zoneRead.IsCompleted)
                {
                    var packet = await zoneRead;
                    IReadOnlyList<FiestaPacket> reply;
                    bool accepted;
                    ZonePortalTransition? transition = null;
                    switch (packet.Opcode)
                    {
                        case 0x2012:
                        case 0x2017:
                        case 0x2019:
                            accepted = movement.TryHandle(packet, out reply);
                            break;
                        case 0x200A:
                        case 0x3C02:
                            if (portals is null) return new(GameplayTransportEnd.UnsupportedZonePacket, packet.Opcode);
                            accepted = portals.TryHandle(packet, out reply, out transition);
                            break;
                        case 0x2401:
                            accepted = session.TryHandleTargetRequest(packet, sightRadius, out reply);
                            break;
                        case 0x242B:
                        case 0x2432:
                            accepted = session.TryHandleNormalAttackCommand(packet, sightRadius, out reply);
                            break;
                        default:
                            return new(GameplayTransportEnd.UnsupportedZonePacket, packet.Opcode);
                    }
                    if (!accepted) return new(GameplayTransportEnd.InvalidZoneCommand, packet.Opcode);
                    foreach (var response in reply)
                        await zone.WritePacketAsync(response, token);
                    if (transition is not null)
                    {
                        movement = new ZoneMovementTransport(session);
                        if (!await ZoneInitialTransport.ReloadAsync(zone, session, transition,
                                portalSettings!, sightRadius, token))
                            return new(GameplayTransportEnd.ZoneNotLoaded);
                    }
                    zoneRead = zone.ReadPacketAsync(token).AsTask();
                }
                if (tick.IsCompleted)
                {
                    if (!await tick) break;
                    int now = serverNowTenths();
                    if (now < 0 || now < lastTick)
                        throw new InvalidOperationException("Invalid trusted gameplay clock.");
                    if (now > lastTick)
                    {
                        // This callback belongs to the serial simulation owner; never tick twice.
                        advanceWorld(now);
                        lastTick = now;
                        foreach (var response in movement.Tick())
                            await zone.WritePacketAsync(response, token);
                        _ = session.TickNormalAttack(sightRadius, now, attackSpeedMs, out var replies);
                        foreach (var response in replies)
                            await zone.WritePacketAsync(response, token);
                    }
                    tick = timer.WaitForNextTickAsync(token).AsTask();
                }
            }
            return new(GameplayTransportEnd.ZoneNotLoaded);
        }
        catch (EndOfStreamException) { return new(GameplayTransportEnd.ConnectionClosed); }
        catch (IOException) { return new(GameplayTransportEnd.ConnectionClosed); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        { return new(GameplayTransportEnd.Cancelled); }
        finally
        {
            lifetime.Cancel();
            // Cancel and observe outstanding reads/timer before handing lifetime back to host.
            var pending = new Task?[] { worldRead, zoneRead, tick }.OfType<Task>();
            foreach (var task in pending)
            {
                try { await task; }
                catch (Exception) when (task.IsFaulted || task.IsCanceled) { /* Primary outcome already determined. */ }
            }
        }
    }
}
