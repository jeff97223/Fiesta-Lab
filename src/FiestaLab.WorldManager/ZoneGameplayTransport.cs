using FiestaLibReloaded.Networking;
using FiestaLab.Core;

namespace FiestaLab.WorldManager;

public enum GameplayTransportEnd
{
    ConnectionClosed, Cancelled, UnsupportedWorldPacket, UnsupportedZonePacket,
    InvalidZoneCommand, ZoneNotLoaded, CrossZoneUnavailable, CrossZoneRejected, ReturnedToLobby
}

public sealed record GameplayTransportResult(GameplayTransportEnd End, ushort? Opcode = null);

/// <summary>Initial serial gameplay dispatcher for an already admitted, loaded session.
/// GameSessionHost owns World, initial Zone and persistence; this loop owns replacement Zone connections.
/// No admission, authentication or additional combat rules are implemented here.</summary>
public static partial class ZoneGameplayTransport
{
    private sealed record ZoneStep(GameplayTransportResult? End,IReadOnlyList<FiestaPacket> Replies,ZonePortalTransition? Transition,bool Deferred=false)
    {
        public static ZoneStep Failed(GameplayTransportEnd end,ushort opcode)=>new(new(end,opcode),Array.Empty<FiestaPacket>(),null);
    }

    private static ZoneStep HandleZonePacket(FiestaPacket packet,WorldSessions.Session session,
        ZoneMovementTransport movement,ZonePortalTransport? portals,int sightRadius,
        ZonePortalSettings? portalSettings,ZoneInventorySettings? inventorySettings,
        Func<int> serverNowTenths,int lastTick,long? laboratoryAccountId,Action<string>? packetDiagnostic,
        Action<string>? mark=null)
    {
        IReadOnlyList<FiestaPacket> reply;
        bool accepted;
        ZonePortalTransition? transition = null;
        // A server menu is single-use. Any competing inventory mutation or
        // new NPC/transfer command invalidates the pending cell confirmation.
        if(packet.Opcode is 0x3003 or 0x3006 or 0x3009 or 0x300B or 0x300D or 0x300F or 0x3010 or 0x3012 or 0x3015 or
            0x105C or 0x1062 or 0x104E or 0x200A ||
            (packet.Opcode==0x2001&&packet.Payload.Length>=3&&packet.Payload.Span[2]==(byte)'&'))
            session.CancelItemDrop();
        switch (packet.Opcode)
        {
            case 0x0804:
            case 0x0805:
                accepted = WorldCharacterOptions.TryHeartbeat(packet, out var heartbeatReply);
                reply = heartbeatReply is null ? Array.Empty<FiestaPacket>() : new[] { heartbeatReply };
                if (accepted)
                    packetDiagnostic?.Invoke(packet.Opcode == 0x0804
                        ? "ZoneGameplay: event=HeartbeatAck"
                        : "ZoneGameplay: event=HeartbeatConsumed");
                break;
            case 0x1071:
            case 0x1072:
                accepted = packet.Payload.IsEmpty;
                reply = Array.Empty<FiestaPacket>();
                if (accepted)
                {
                    session.SetLogoutReady(packet.Opcode == 0x1071);
                    packetDiagnostic?.Invoke(session.LogoutReady
                        ? "ZoneGameplay: event=LogoutReady"
                        : "ZoneGameplay: event=LogoutCancelled");
                }
                break;
            case 0x0C18:
                // Zone copy of the native confirmation. World owns the
                // lobby transition, irrespective of inter-socket ordering.
                accepted = packet.Payload.Length == 1 && packet.Payload.Span[0] == 1;
                reply = Array.Empty<FiestaPacket>();
                break;
            case 0x2001:
                var chatDisposition = ZoneLaboratoryCommands.TryHandle(packet, session,
                    laboratoryAccountId, inventorySettings, portalSettings, out reply, out transition,mark)
                    ?? ZoneChatTransport.Handle(packet, session.Handle, out reply);
                packetDiagnostic?.Invoke($"ZoneGameplay: event=Chat; disposition={chatDisposition}");
                accepted = true;
                break;
            case 0x7C06:
                var character = session.SelectedCharacter();
                accepted = packet.Payload.IsEmpty && character is not null;
                reply = accepted ? new[] { WorldCharacterOptions.EncodePrisonInfo(character!) }
                    : Array.Empty<FiestaPacket>();
                break;
            case 0x2003:
            case 0x2005:
            case 0x2012:
            case 0x2017:
            case 0x2019:
                accepted = movement.TryHandle(packet, out reply);
                break;
            case 0x3C02 when session.HasPendingItemDrop:
                if(inventorySettings is null)return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted=session.TryConfirmItemDrop(packet,inventorySettings,portalSettings,out reply);
                break;
            case 0x200A:
            case 0x3C02:
                if (portals is null) return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted = portals.TryHandle(packet, out reply, out transition);
                break;
            case 0x200B:
                accepted=packet.Payload.IsEmpty;
                if(accepted) session.CloseMerchant();
                reply=Array.Empty<FiestaPacket>();
                break;
            case 0x302C:
                accepted = ZoneSecondaryRequests.TryRewardInventory(packet, out reply);
                if (accepted)
                    packetDiagnostic?.Invoke("ZoneGameplay: event=RewardInventoryPageSent; count=0");
                break;
            case 0x5007:
            case 0x5009:
                int stoneNow=serverNowTenths();
                if(stoneNow<0 || stoneNow<lastTick)
                    throw new InvalidOperationException("Invalid trusted gameplay clock.");
                accepted=session.TryHandleSoulStoneUse(packet,portalSettings,stoneNow,out reply);
                break;
            case 0x5001:
            case 0x5002:
                accepted=session.TryHandleSoulStonePurchase(packet,out reply);
                break;
            case 0x3003:
                if(portalSettings is null || inventorySettings is null)
                    return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted=session.TryHandleMerchantPurchase(packet,portalSettings,inventorySettings,out reply);
                break;
            case 0x3006:
                if(portalSettings is null || inventorySettings is null)
                    return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted=session.TryHandleMerchantSale(packet,portalSettings,inventorySettings,out reply);
                break;
            case 0x4811:
                accepted=session.TryHandleEmpowerment(packet,inventorySettings,out reply);
                break;
            case 0x105C:
            case 0x1062:
                accepted=session.TryHandleFreeStat(packet,inventorySettings,out reply);
                break;
            case 0x104E:
                if (portalSettings?.RevivePoint is null)
                    return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted = session.TryHandleRevive(packet, portalSettings, out transition);
                reply = Array.Empty<FiestaPacket>();
                break;
            case 0x3007:
                if(inventorySettings is null)return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                portals?.Cancel();
                accepted=session.TryBeginItemDrop(packet,inventorySettings,portalSettings,out reply);
                break;
            case 0x3009:
                if (inventorySettings is null) return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted = session.TryHandlePickupCommand(packet, inventorySettings, sightRadius, out reply);
                break;
            case 0x3015:
                if (inventorySettings is null) return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                int useNow = serverNowTenths();
                if (useNow < 0 || useNow < lastTick)
                    throw new InvalidOperationException("Invalid trusted gameplay clock.");
                accepted = session.TryHandleSkillScrollUse(packet,inventorySettings,useNow,out reply);
                if(reply.Any(p=>p.Opcode==0x2047))movement.StopForRideCast();
                break;
            case 0x2044:
                if(inventorySettings is null)return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted=session.TryHandleRideFeed(packet,inventorySettings,out reply);
                break;
            case 0x3019:
                accepted = session.TryHandleItemUseAbort(packet,out reply);
                break;
            case 0x300B:
            case 0x300D:
            case 0x300F:
            case 0x3010:
            case 0x3012:
                if (inventorySettings is null) return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                accepted = session.TryHandleInventoryCommand(packet, inventorySettings, out reply);
                break;
            case 0x2020:
            case 0x2022:
                accepted=session.TryHandleEmoteCommand(packet,out reply);
                break;
            case 0x2024:
                accepted=session.TryHandleJumpCommand(packet,out reply);
                break;
            case 0x2008:
                accepted = session.TryHandleStanceCommand(packet, out reply);
                break;
            case 0x2401:
            case 0x2408:
                accepted = session.TryHandleTargetRequest(packet, sightRadius, out reply);
                break;
            case 0x2440:
            case 0x2441:
                // Use the same trusted monotonic clock as normal attacks.
                int castNow = serverNowTenths();
                if (castNow < 0 || castNow < lastTick)
                    throw new InvalidOperationException("Invalid trusted gameplay clock.");
                accepted = packet.Opcode==0x2441
                    ?session.TryHandleFieldSkillCommand(packet,sightRadius,castNow,out reply,movement.IsMoving)
                    :session.TryHandleObjectSkillCommand(packet,sightRadius,castNow,out reply,movement.IsMoving);
                break;
            case 0x2437:
            case 0x2444:
                accepted=session.TryHandleSkillAbort(packet,out reply);
                break;
            case 0x242B:
            case 0x2432:
                accepted = session.TryHandleNormalAttackCommand(packet, sightRadius, out reply,movement.IsMoving);
                break;
            default:
                if(ZoneSecondaryRequests.IsDeferredGameplayOpcode(packet.Opcode))
                {
                    if(!packet.Payload.IsEmpty)
                        return ZoneStep.Failed(GameplayTransportEnd.InvalidZoneCommand,packet.Opcode);
                    packetDiagnostic?.Invoke($"ZoneGameplay: event=KnownGameplayRequestDeferred; opcode=0x{packet.Opcode:X4}; length=0");
                    return new(null,ZoneSecondaryRequests.DeferredResponse(packet.Opcode),null,Deferred:true);
                }
                if (!ZoneSecondaryRequests.IsIgnorable(packet))
                    return ZoneStep.Failed(GameplayTransportEnd.UnsupportedZonePacket,packet.Opcode);
                // Explicitly unsupported secondary UI: no domain call,
                // no fabricated reply, no interruption of gameplay.
                packetDiagnostic?.Invoke($"ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}");
                return new(null,Array.Empty<FiestaPacket>(),null,Deferred:true);
        }
        if (!accepted) return ZoneStep.Failed(GameplayTransportEnd.InvalidZoneCommand,packet.Opcode);
        return new(null,reply,transition);
    }

    public static async Task<GameplayTransportResult> RunAsync(
        FiestaConnection world, FiestaConnection zone, WorldSessions.Session session,
        int sightRadius, ushort attackSpeedMs, Func<int> serverNowTenths,
        Action<int> advanceWorld, CancellationToken ct, ZonePortalSettings? portalSettings = null,
        ZoneInventorySettings? inventorySettings = null,
        Func<IReadOnlyList<MapCombatTick>>? combatFrames = null, int previousWorldTick = -1,
        Action? afterWorldTick = null, Action<string>? packetDiagnostic = null,
        long? laboratoryAccountId = null)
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
        var initialZone = zone;
        var movement = new ZoneMovementTransport(session);
        var portals = portalSettings is null ? null : new ZonePortalTransport(session, portalSettings);
        if (previousWorldTick < -1) throw new ArgumentOutOfRangeException(nameof(previousWorldTick));
        int lastTick = previousWorldTick;
        Task<FiestaPacket>? worldRead = null, zoneRead = null;
        Task<bool>? tick = null;
        try
        {
            if (inventorySettings is not null)
                foreach (var response in session.SyncItemSight(sightRadius))
                    await zone.WritePacketAsync(response, token);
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
                    // Native NA2016 sends 0C18/1 to World, then Zone, followed
                    // by AVATAR_LIST_REQ on the still authenticated World.
                    if (packet.Opcode == 0x0C18 && packet.Payload.Length == 1 && packet.Payload.Span[0] == 1)
                    {
                        if (session.ReturnToLobby() != Outcome.Ok)
                            return new(GameplayTransportEnd.InvalidZoneCommand, packet.Opcode);
                        return new(GameplayTransportEnd.ReturnedToLobby, packet.Opcode);
                    }
                    FiestaPacket? response;
                    if (!WorldCharacterOptions.TryHeartbeat(packet, out response))
                    {
                        var character = session.SelectedCharacter();
                        if (character is null || !WorldCharacterOptions.TryReply(character, session, packet, out response))
                            return new(GameplayTransportEnd.UnsupportedWorldPacket, packet.Opcode);
                    }
                    WorldCharacterOptions.DiagnoseGameplay(packet,packetDiagnostic);
                    if (response is not null)
                        await world.WritePacketAsync(response, token);
                    worldRead = world.ReadPacketAsync(token).AsTask();
                }
                if (zoneRead.IsCompleted)
                {
                    var packet = await zoneRead;
                    packetDiagnostic?.Invoke($"ZoneGameplay: event=PacketReceived; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}");
                    var step=HandleZonePacket(packet,session,movement,portals,sightRadius,portalSettings,
                        inventorySettings,serverNowTenths,lastTick,laboratoryAccountId,packetDiagnostic);
                    if(step.End is not null)return step.End;
                    var reply=step.Replies;
                    var transition=step.Transition;
                    foreach (var response in reply)
                        await zone.WritePacketAsync(response, token);
                    if (transition is not null)
                    {
                        movement = new ZoneMovementTransport(session);
                        if (transition.Reconnect)
                        {
                            var cross = portalSettings!.CrossZone!;
                            await zone.WritePacketAsync(transition.Command, token);
                            // The old transport no longer owns gameplay. No read is pending on it.
                            zone.Dispose();
                            using var handoff = CancellationTokenSource.CreateLinkedTokenSource(token);
                            handoff.CancelAfter(TimeSpan.FromSeconds(30));
                            FiestaConnection? replacement;
                            try
                            {
                                replacement = await cross.AcceptAuthorizedPeer(session, transition.Route, handoff.Token);
                            }
                            catch (OperationCanceledException) when (!token.IsCancellationRequested)
                            {
                                return new(GameplayTransportEnd.CrossZoneUnavailable);
                            }
                            if (replacement is null || ReferenceEquals(replacement, zone) ||
                                ReferenceEquals(replacement, initialZone) || ReferenceEquals(replacement, world))
                                return new(GameplayTransportEnd.CrossZoneUnavailable);
                            zone = replacement;
                            if (worldRead.IsCompleted) return new(GameplayTransportEnd.ConnectionClosed);
                            try
                            {
                                var entry = await zone.ReadPacketAsync(handoff.Token);
                                if (!session.ValidateTransferredZoneEntry(transition.Route, entry, cross.Integrity))
                                    return new(GameplayTransportEnd.CrossZoneRejected);
                            }
                            catch (OperationCanceledException) when (!token.IsCancellationRequested)
                            {
                                return new(GameplayTransportEnd.CrossZoneUnavailable);
                            }
                            if (!await ZoneInitialTransport.ExchangeAsync(zone, session, transition.Route,
                                    portalSettings.ResolveMapName, cross.Skills, cross.Attributes,
                                    portalSettings.Catalog, portalSettings.Mobs, sightRadius, token, null, packetDiagnostic))
                                return new(GameplayTransportEnd.ZoneNotLoaded);
                        }
                        else if (!await ZoneInitialTransport.ReloadAsync(zone, session, transition,
                                portalSettings!, sightRadius, token, packetDiagnostic))
                            return new(GameplayTransportEnd.ZoneNotLoaded);
                        WorldLobbyDiagnostic.Report(packetDiagnostic,$"ZoneInitialLoad: event=MapChanged; map_id={transition.Route.MapId}");
                    }
                    if (combatFrames is not null)
                        foreach (var response in session.SyncMobSight(sightRadius))
                            await zone.WritePacketAsync(response, token);
                    if (inventorySettings is not null)
                        foreach (var response in session.SyncItemSight(sightRadius))
                            await zone.WritePacketAsync(response, token);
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
                        if (combatFrames is not null &&
                            combatFrames().SingleOrDefault(f=>f.MapId==session.LoadedMapId && f.TimeTenths==now) is { } frame)
                            foreach (var response in session.SyncMobSight(sightRadius,frame))
                                await zone.WritePacketAsync(response, token);
                        if (portalSettings?.RevivePoint is not null)
                            foreach (var response in session.SyncDeathMenu())
                                await zone.WritePacketAsync(response, token);
                        foreach (var response in movement.Tick())
                            await zone.WritePacketAsync(response, token);
                        if(inventorySettings is not null)
                            foreach(var response in session.TickSkillScroll(inventorySettings,now))
                                await zone.WritePacketAsync(response,token);
            if (portalSettings?.RevivePoint is not null)
                foreach (var response in session.SyncDeathMenu())
                    await zone.WritePacketAsync(response, token);
                        foreach(var response in session.TickSoulStoneUse(portalSettings,now))
                            await zone.WritePacketAsync(response,token);
                        foreach(var response in session.TickObjectSkill(now))
                            await zone.WritePacketAsync(response,token);
                        _ = session.TickNormalAttack(sightRadius, now,
                            session.NormalAttackSpeed(inventorySettings?.Catalog) ?? attackSpeedMs, out var replies,movement.IsMoving);
                        foreach (var response in replies)
                            await zone.WritePacketAsync(response, token);
                        if (combatFrames is not null)
                            foreach (var response in session.SyncMobSight(sightRadius))
                                await zone.WritePacketAsync(response, token);
                        if (inventorySettings is not null)
                            foreach (var response in session.SyncItemSight(sightRadius))
                                await zone.WritePacketAsync(response, token);
                        foreach(var response in session.SyncOwnedCurse())
                            await zone.WritePacketAsync(response,token);
                        // Persistence observes the completed tick, including player actions.
                        afterWorldTick?.Invoke();
                    }
                    foreach(var response in session.SyncPlayerSight(sightRadius))
                        await zone.WritePacketAsync(response,token);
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
            if (!ReferenceEquals(zone, initialZone)) zone.Dispose();
        }
    }
}
