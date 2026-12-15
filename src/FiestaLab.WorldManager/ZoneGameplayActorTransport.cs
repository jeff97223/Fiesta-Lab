using System.Threading.Channels;
using FiestaLab.Core;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public static partial class ZoneGameplayTransport
{
    private sealed record Outbound(IReadOnlyList<FiestaPacket> Packets,TaskCompletionSource? Barrier=null);
    private sealed record WorldStep(GameplayTransportResult? End,FiestaPacket? Reply);

    // Every domain command and per-player tick runs synchronously on the map
    // actor. A single per-peer writer owns all Zone output, including broadcasts.
    public static async Task<GameplayTransportResult> RunActorAsync(
        FiestaConnection world,FiestaConnection zone,WorldSessions.Session session,MapActorRuntime actors,
        int sightRadius,ushort attackSpeedMs,CancellationToken ct,
        ZonePortalSettings? portalSettings=null,ZoneInventorySettings? inventorySettings=null,
        long? laboratoryAccountId=null,Action<string>? packetDiagnostic=null)
    {
        int mapId=session.CurrentMapId;
        if(mapId==0)return new(GameplayTransportEnd.ZoneNotLoaded);
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=lifetime.Token;
        var initialZone=zone;
        var output=Channel.CreateBounded<Outbound>(new BoundedChannelOptions(128)
        {SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
        var movement=new ZoneMovementTransport(session);
        var portals=portalSettings is null?null:new ZonePortalTransport(session,portalSettings);
        Task<FiestaPacket>? worldRead=null,zoneRead=null;
        IAsyncDisposable? subscription=null;
        void Queue(IEnumerable<FiestaPacket> packets)
        {
            var batch=packets.ToArray();
            if(batch.Length!=0&&!output.Writer.TryWrite(new(batch)))lifetime.Cancel();
        }
        async Task WriteLoop()
        {
            try
            {
                await foreach(var batch in output.Reader.ReadAllAsync(token))
                {
                    foreach(var packet in batch.Packets)await zone.WritePacketAsync(packet,token);
                    batch.Barrier?.TrySetResult();
                }
            }
            finally{lifetime.Cancel();}
        }
        Task writer=WriteLoop();
        async Task FlushAsync()
        {
            var barrier=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await output.Writer.WriteAsync(new(Array.Empty<FiestaPacket>(),barrier),token);
            await barrier.Task.WaitAsync(token);
        }
        void Broadcast(IReadOnlyList<FiestaPacket> replies)
        {
            if(session.CurrentRoute is not {} route)return;
            var shared=replies.Where(p=>p.Opcode is 0x2447 or 0x2448 or 0x244A or 0x243D or
                0x2450 or 0x2457 or 0x2452 or 0x2451 or 0x2438 or 0x2025)
                .Select(p=>p.Opcode==0x2450?ZoneMagicSkillCodec.ProjectPeerFieldStart(p,route.Identity.Handle):p).ToArray();
            if(shared.Length!=0)actors.PublishCombat(route,shared);
        }
        void OnTick(int now,MapCombatTick frame)
        {
            try
            {
                if(token.IsCancellationRequested||session.CurrentMapId!=frame.MapId||!session.IsZoneLoaded)return;
                var replies=new List<FiestaPacket>();
                var incoming=session.SyncMobSight(sightRadius,frame);
                replies.AddRange(incoming);
                // Map-frame periodic deaths are already projected independently
                // for every viewer with the mob in sight. Rebroadcasting 244A
                // races the next subscriber's sight update and duplicates death.
                // Victim-owned mob strikes still require their peer broadcast.
                Broadcast(incoming.Where(p=>p.Opcode!=0x244A).ToArray());
                if(portalSettings?.RevivePoint is not null)replies.AddRange(session.SyncDeathMenu());
                replies.AddRange(movement.Tick());
                if(inventorySettings is not null)replies.AddRange(session.TickSkillScroll(inventorySettings,now));
                replies.AddRange(session.TickSoulStoneUse(portalSettings,now));
                var skills=session.TickObjectSkill(now);
                replies.AddRange(skills);Broadcast(skills);
                _=session.TickNormalAttack(sightRadius,now,session.NormalAttackSpeed(inventorySettings?.Catalog)??attackSpeedMs,out var attacks);
                replies.AddRange(attacks);Broadcast(attacks);
                replies.AddRange(session.SyncMobSight(sightRadius));
                if(inventorySettings is not null)replies.AddRange(session.SyncItemSight(sightRadius));
                replies.AddRange(session.SyncOwnedCurse());
                replies.AddRange(session.SyncPlayerSight(sightRadius));
                Queue(replies);
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {packetDiagnostic?.Invoke("MapGameplay: tick failure="+e.GetType().Name);lifetime.Cancel();}
        }
        void OnPeerCombat(CombatRoute source,IReadOnlyList<FiestaPacket> replies)
        {
            try
            {
                if(session.CurrentMapId==source.MapId&&source.Identity.Handle!=session.Handle&&session.CanObservePeer(source,sightRadius))
                    Queue(session.ProjectPeerCombat(source,replies));
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {packetDiagnostic?.Invoke("MapGameplay: peer projection failure="+e.GetType().Name);lifetime.Cancel();}
        }
        async Task SubscribeAsync()
        {
            int id=session.CurrentMapId;
            subscription=await actors.SubscribeAsync(id,OnTick,token,OnPeerCombat);
        }
        try
        {
            bool loaded=await actors.InvokeAsync(mapId,()=>
            {
                if(!session.IsZoneLoaded)return false;
                if(inventorySettings is not null)Queue(session.SyncItemSight(sightRadius));
                if(portalSettings?.RevivePoint is not null)Queue(session.SyncDeathMenu());
                return true;
            },token);
            if(!loaded)return new(GameplayTransportEnd.ZoneNotLoaded);
            await SubscribeAsync();
            worldRead=world.ReadPacketAsync(token).AsTask();
            zoneRead=zone.ReadPacketAsync(token).AsTask();
            while(!token.IsCancellationRequested)
            {
                await Task.WhenAny(worldRead,zoneRead,writer);
                token.ThrowIfCancellationRequested();
                if(worldRead.IsCompleted)
                {
                    var packet=await worldRead;
                    var step=await actors.InvokeAsync(session.CurrentMapId,()=>
                    {
                        if(packet.Opcode==0x0C18&&packet.Payload.Length==1&&packet.Payload.Span[0]==1)
                            return new WorldStep(new(session.ReturnToLobby()==Outcome.Ok?
                                GameplayTransportEnd.ReturnedToLobby:GameplayTransportEnd.InvalidZoneCommand,packet.Opcode),null);
                        if(!WorldCharacterOptions.TryHeartbeat(packet,out var reply))
                        {
                            var character=session.SelectedCharacter();
                            if(character is null||!WorldCharacterOptions.TryReply(character,session.KqRefresh,packet,out reply))
                                return new WorldStep(new(GameplayTransportEnd.UnsupportedWorldPacket,packet.Opcode),null);
                        }
                        WorldCharacterOptions.DiagnoseGameplay(packet,packetDiagnostic);
                        return new WorldStep(null,reply);
                    },token);
                    if(step.End is not null)return step.End;
                    if(step.Reply is not null)await world.WritePacketAsync(step.Reply,token);
                    worldRead=world.ReadPacketAsync(token).AsTask();
                }
                if(zoneRead.IsCompleted)
                {
                    var packet=await zoneRead;
                    packetDiagnostic?.Invoke($"ZoneGameplay: event=PacketReceived; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}");
                    int sourceMap=session.CurrentMapId;
                    var step=await actors.InvokeAsync(sourceMap,()=>
                    {
                        int now=actors.NowTenths(sourceMap);
                        var result=HandleZonePacket(packet,session,movement,portals,sightRadius,portalSettings,
                            inventorySettings,()=>now,now,laboratoryAccountId,packetDiagnostic);
                        if(result.End is not null)return result;
                        Queue(result.Replies);Broadcast(result.Replies);
                        if(result.Transition is null)
                        {
                            Queue(session.SyncMobSight(sightRadius));
                            if(inventorySettings is not null)Queue(session.SyncItemSight(sightRadius));
                        }
                        return result;
                    },token,destinationMap:()=>packet.Opcode switch
                    {
                        0x3C02=>portals?.PendingDestination,
                        0x104E=>portalSettings?.RevivePoint?.Invoke(sourceMap)?.MapId,
                        0x2001=>ZoneLaboratoryCommands.TransferDestination(packet,session,laboratoryAccountId,portalSettings),
                        _=>null
                    });
                    if(step.End is not null)return step.End;
                    if(step.Transition is {} transition)
                    {
                        if(subscription is not null){await subscription.DisposeAsync();subscription=null;}
                        // Previous scene frames are written before the reload command;
                        // there is no subscribed tick writer during the handoff.
                        await FlushAsync();
                        movement=new ZoneMovementTransport(session);
                        if(transition.Reconnect)
                        {
                            var cross=portalSettings!.CrossZone!;
                            await zone.WritePacketAsync(transition.Command,token);
                            zone.Dispose();
                            using var handoff=CancellationTokenSource.CreateLinkedTokenSource(token);
                            handoff.CancelAfter(TimeSpan.FromSeconds(30));
                            var replacement=await cross.AcceptAuthorizedPeer(session,transition.Route,handoff.Token);
                            if(replacement is null||ReferenceEquals(replacement,zone)||ReferenceEquals(replacement,initialZone)||ReferenceEquals(replacement,world))
                                return new(GameplayTransportEnd.CrossZoneUnavailable);
                            zone=replacement;
                            if(worldRead.IsCompleted)return new(GameplayTransportEnd.ConnectionClosed);
                            var entry=await zone.ReadPacketAsync(handoff.Token);
                            if(!await actors.InvokeAsync(transition.Route.MapId,()=>session.ValidateTransferredZoneEntry(transition.Route,entry,cross.Integrity),token))
                                return new(GameplayTransportEnd.CrossZoneRejected);
                            if(!await ZoneInitialTransport.ExchangeAsync(zone,session,transition.Route,
                                portalSettings.ResolveMapName,cross.Skills,cross.Attributes,portalSettings.Catalog,
                                portalSettings.Mobs,sightRadius,token,null,packetDiagnostic,actors))
                                return new(GameplayTransportEnd.ZoneNotLoaded);
                        }
                        else if(!await ZoneInitialTransport.ReloadAsync(zone,session,transition,portalSettings!,
                            sightRadius,token,packetDiagnostic,actors))
                            return new(GameplayTransportEnd.ZoneNotLoaded);
                        await SubscribeAsync();
                    }
                    zoneRead=zone.ReadPacketAsync(token).AsTask();
                }
            }
            return new(GameplayTransportEnd.Cancelled);
        }
        catch(EndOfStreamException){return new(GameplayTransportEnd.ConnectionClosed);}
        catch(IOException){return new(GameplayTransportEnd.ConnectionClosed);}
        catch(OperationCanceledException) when(token.IsCancellationRequested){return new(GameplayTransportEnd.Cancelled);}
        finally
        {
            lifetime.Cancel();
            if(subscription is not null)await subscription.DisposeAsync();
            output.Writer.TryComplete();
            foreach(var task in new Task?[]{worldRead,zoneRead,writer}.OfType<Task>())
                try{await task;}catch(Exception) when(task.IsCanceled||task.IsFaulted){}
            if(!ReferenceEquals(zone,initialZone))zone.Dispose();
        }
    }
}
