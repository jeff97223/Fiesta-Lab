using System.Threading.Channels;
using System.Buffers.Binary;
using FiestaLab.Diagnostics;
using FiestaLab.Login;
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
        var collector=ConnectionDiagnostics.Collector(zone);
        DiagnosticContext? pendingTrace=null;
        ushort pendingDiagnosticSkill=0;
        DiagnosticContext At(FiestaPacket? packet,int now)
        {
            int id=session.CurrentMapId;
            return ConnectionDiagnostics.Context(zone,packet) with {MapId=id,MapEpoch=actors.DiagnosticEpoch(id),MapTick=now};
        }
        Dictionary<string,object?> SkillData(int now,ushort skillId)
            =>new(){{"map_tick",now},{"caster_handle",session.Handle},{"skill_id",skillId},
                {"skill_sequence",session.DiagnosticSkillSequence}};
        DiagnosticContext WithDecision(DiagnosticContext context,DiagnosticDecision decision,ushort skillId,int now,
            DiagnosticGap? gap=null,DiagnosticReason? reason=null,ushort? opcode=null,
            IReadOnlyDictionary<string,object?>? fields=null)
        {
            var data=SkillData(now,skillId);
            if(fields is not null)foreach(var pair in fields)data[pair.Key]=pair.Value;
            Guid? id=collector?.RecordDecision(decision,DiagnosticComponent.Zone,context,gap,reason,opcode,data);
            return context with {ParentEventId=id??context.ParentEventId};
        }
        void TagReplies(IReadOnlyList<FiestaPacket> packets,DiagnosticContext context,ushort skillId,int now)
        {
            if(collector is null)return;
            var data=SkillData(now,skillId);
            foreach(var packet in packets)ConnectionDiagnostics.Tag(packet,new(context,data));
        }
        void ObserveSkillReplies(IReadOnlyList<FiestaPacket> packets,DiagnosticContext context,ushort skillId,int now)
        {
            if(collector is null)return;
            var launch=packets.Any(p=>p.Opcode==0x2457)?WithDecision(context,DiagnosticDecision.SkillLaunched,skillId,now,opcode:0x2457):context;
            var impact=launch;
            if(session.LastSkillObservation is {} observation)
            {
                var data=new Dictionary<string,object?>{{"sp_cost",observation.SpCost},{"targets_selected",observation.Selected}};
                if(observation.InRadius is int inside){data["targets_in_radius"]=inside;data["targets_excluded"]=inside-observation.Selected;}
                if(observation.Eligible is int eligible)data["targets_eligible"]=eligible;
                impact=WithDecision(launch,DiagnosticDecision.SkillImpact,skillId,now,opcode:0x2452,fields:data);
            }
            else if(packets.Any(p=>p.Opcode==0x2438))
                impact=WithDecision(launch,DiagnosticDecision.SkillCancelled,skillId,now,reason:DiagnosticReason.Cancelled,opcode:0x2438);
            var dataForPackets=SkillData(now,skillId);
            foreach(var packet in packets)
                ConnectionDiagnostics.Tag(packet,new(packet.Opcode is 0x2450 or 0x244E?context:
                    packet.Opcode==0x2457?launch:impact,dataForPackets));
            pendingTrace=session.HasDiagnosticPendingSkill?launch:null;
        }
        void ObserveMovementCorrection(IReadOnlyList<FiestaPacket> packets,DiagnosticContext context,int now)
        {
            if(collector is null||movement.LastCorrection is not {} correction)return;
            var data=new Dictionary<string,object?>{{"map_tick",now},
                {"movement_server_x",correction.Position.X},{"movement_server_y",correction.Position.Y}};
            if(correction.ReportedStart is {} from){data["movement_from_x"]=from.X;data["movement_from_y"]=from.Y;}
            if(correction.Destination is {} goal){data["movement_goal_x"]=goal.X;data["movement_goal_y"]=goal.Y;}
            var id=collector.RecordDecision(DiagnosticDecision.MovementCorrection,DiagnosticComponent.Zone,context,
                DiagnosticGap.RULE_REJECTED,correction.Reason,0x201B,data);
            foreach(var packet in packets.Where(p=>p.Opcode==0x201B))
                ConnectionDiagnostics.Tag(packet,new(context with {ParentEventId=id??context.ParentEventId},data));
        }
        void ObserveRequest(FiestaPacket packet,ZoneStep step,DiagnosticContext context,int now)
        {
            if(collector is null)return;
            if(packet.Opcode is 0x2003 or 0x2005 or 0x2012 or 0x2017 or 0x2019)
            {
                ObserveMovementCorrection(step.Replies,context,now);
                if(movement.LastResyncAgeMilliseconds is int age)
                    collector.RecordDecision(DiagnosticDecision.MovementResynchronized,DiagnosticComponent.Zone,context,
                        opcode:packet.Opcode,data:new Dictionary<string,object?>{{"map_tick",now},{"movement_history_age_ms",age},{"movement_history_window_ms",movement.HistoryWindowMilliseconds}});
            }
            if(packet.Opcode is 0x2440 or 0x2441)
            {
                ushort skillId=packet.Payload.Length>=2?BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span):(ushort)0;
                var failure=step.Replies.FirstOrDefault(p=>p.Opcode==0x2434);
                if(step.End is not null||failure is not null)
                {
                    int availability=session.DiagnosticSkillAvailability(skillId);
                    ushort error=failure is not null&&failure.Payload.Length>=2?BinaryPrimitives.ReadUInt16LittleEndian(failure.Payload.Span):(ushort)0;
                    var gap=step.End is not null||error is 0xFC8 or 0xFCA or 0xFCB?DiagnosticGap.RULE_REJECTED:availability switch
                    {-1=>DiagnosticGap.MISSING_DATA,1=>DiagnosticGap.PARTIAL_SUPPORT,_=>DiagnosticGap.RULE_REJECTED};
                    var reason=step.End is not null?DiagnosticReason.InvalidShape:gap==DiagnosticGap.PARTIAL_SUPPORT?
                        DiagnosticReason.UnsupportedSkill:error switch {0xFC8=>DiagnosticReason.Cooldown,
                            0xFCA=>DiagnosticReason.OutOfRange,0xFCB=>DiagnosticReason.InvalidTarget,_=>DiagnosticReason.CastRefused};
                    var rejected=WithDecision(context,DiagnosticDecision.SkillRejected,skillId,now,gap,reason,packet.Opcode,
                        new Dictionary<string,object?>{{"cast_error",error}});
                    TagReplies(step.Replies,rejected,skillId,now);
                    return;
                }
                var accepted=WithDecision(context,DiagnosticDecision.SkillAccepted,skillId,now,opcode:packet.Opcode);
                pendingDiagnosticSkill=skillId;
                ObserveSkillReplies(step.Replies,accepted,skillId,now);
                return;
            }
            if(step.End is {End:GameplayTransportEnd.UnsupportedZonePacket})
                collector.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.Zone,context,
                    NativeOpcodeNames.Find(packet.Opcode) is null?DiagnosticGap.UNKNOWN_OPCODE:DiagnosticGap.KNOWN_UNIMPLEMENTED,
                    DiagnosticReason.NoHandler,packet.Opcode,new Dictionary<string,object?>{{"map_tick",now}});
            else if(step.End is {End:GameplayTransportEnd.InvalidZoneCommand})
                collector.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.Zone,context,
                    DiagnosticGap.RULE_REJECTED,DiagnosticReason.InvalidShape,packet.Opcode);
            else if(step.Deferred)
                collector.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.Zone,context,
                    DiagnosticGap.KNOWN_UNIMPLEMENTED,DiagnosticReason.NoHandler,packet.Opcode,
                    new Dictionary<string,object?>{{"map_tick",now}});
            else if(packet.Opcode==0x0805)
                collector.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.Zone,context,
                    DiagnosticGap.INTENTIONAL_IGNORE,opcode:packet.Opcode);
            if(pendingTrace is {} pending&&!session.HasDiagnosticPendingSkill)
            {
                var cancelled=WithDecision(pending with {MapTick=now},DiagnosticDecision.SkillCancelled,pendingDiagnosticSkill,now,
                    reason:DiagnosticReason.Cancelled);
                TagReplies(step.Replies.Where(p=>p.Opcode==0x2438).ToArray(),cancelled,pendingDiagnosticSkill,now);
                pendingTrace=null;
            }
        }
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
                0x2450 or 0x2457 or 0x2452 or 0x2451 or 0x2438 or 0x2021 or 0x2023 or 0x2025 or 0x2456 or 0x2069)
                .Select(p=>p.Opcode==0x2450?ConnectionDiagnostics.CopyTag(p,ZoneMagicSkillCodec.ProjectPeerFieldStart(p,route.Identity.Handle)):p).ToArray();
            if(shared.Length!=0)actors.PublishCombat(route,shared);
        }
        void PublishMovementIntent()
        {
            if(!session.SupportsTimedMovement||session.CurrentRoute is not {} route)return;
            var next=movement.PeerIntent;
            if(session.MovementIntent==next)return;
            session.MovementIntent=next;
            actors.PublishMovementChanged(route);
        }
        void OnPeerMovementChanged(CombatRoute source)
        {
            try
            {
                if(!token.IsCancellationRequested&&session.CurrentRoute is {} viewer&&viewer!=source&&session.CanObservePeer(source,sightRadius))
                    Queue(session.SyncPlayerSight(sightRadius));
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {packetDiagnostic?.Invoke("MapGameplay: peer movement failure="+e.GetType().Name);lifetime.Cancel();}
        }
        void AdvanceMovement(int id,long nowMilliseconds)
        {
            if(token.IsCancellationRequested||session.CurrentMapId!=id||!session.IsZoneLoaded||!session.SupportsTimedMovement)return;
            var replies=movement.AdvanceTo(nowMilliseconds);
            if(collector is not null&&movement.LastCorrection is not null)
                ObserveMovementCorrection(replies,At(null,actors.NowTenths(id)),actors.NowTenths(id));
            Queue(replies);
            PublishMovementIntent();
        }
        void OnMovementPulse(int id,long nowMilliseconds)
        {
            try{AdvanceMovement(id,nowMilliseconds);}
            catch(Exception e) when(e is not OutOfMemoryException)
            {packetDiagnostic?.Invoke("MapGameplay: movement failure="+e.GetType().Name);lifetime.Cancel();}
        }
        void OnMobMotionChanged(int id)
        {
            try
            {
                if(!token.IsCancellationRequested&&session.CurrentMapId==id&&session.IsZoneLoaded)
                {
                    Queue(session.SyncMobSight(sightRadius));
                    Queue(session.SyncPlayerSight(sightRadius));
                }
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {packetDiagnostic?.Invoke("MapGameplay: mob motion projection failure="+e.GetType().Name);lifetime.Cancel();}
        }
        void OnTick(int now,MapCombatTick frame)
        {
            try
            {
                if(token.IsCancellationRequested||session.CurrentMapId!=frame.MapId||!session.IsZoneLoaded)return;
                if(collector is not null)ConnectionDiagnostics.SetMap(zone,frame.MapId,actors.DiagnosticEpoch(frame.MapId),now);
                var replies=movement.SyncForcedMotion().ToList();
                var incoming=session.SyncMobSight(sightRadius,frame);
                replies.AddRange(incoming);
                // Map-frame periodic deaths are already projected independently
                // for every viewer with the mob in sight. Rebroadcasting 244A
                // races the next subscriber's sight update and duplicates death.
                // Victim-owned mob strikes still require their peer broadcast.
                Broadcast(incoming.Where(p=>p.Opcode!=0x244A).ToArray());
                if(!session.SupportsTimedMovement)
                {
                    var moveReplies=movement.Tick();
                    if(collector is not null)ObserveMovementCorrection(moveReplies,At(null,now),now);
                    replies.AddRange(moveReplies);
                }
                if(inventorySettings is not null)replies.AddRange(session.TickSkillScroll(inventorySettings,now));
                if(portalSettings?.RevivePoint is not null)replies.AddRange(session.SyncDeathMenu());
                replies.AddRange(session.TickSoulStoneUse(portalSettings,now));
                var skills=session.TickObjectSkill(now);
                if(pendingTrace is {} trace&&skills.Count!=0)
                    ObserveSkillReplies(skills,trace with {MapTick=now},pendingDiagnosticSkill,now);
                else if(pendingTrace is {} cancelledTrace&&!session.HasDiagnosticPendingSkill)
                {
                    WithDecision(cancelledTrace with {MapTick=now},DiagnosticDecision.SkillCancelled,pendingDiagnosticSkill,now,reason:DiagnosticReason.Cancelled);
                    pendingTrace=null;
                }
                replies.AddRange(skills);Broadcast(skills);
                _=session.TickNormalAttack(sightRadius,now,session.NormalAttackSpeed(inventorySettings?.Catalog)??attackSpeedMs,out var attacks,movement.IsMoving);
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
                if(session.CurrentMapId!=source.MapId||source.Identity.Handle==session.Handle)return;
                bool visible=session.CanObservePeer(source,sightRadius);
                // Forced motion belongs to the target, not the caster's
                // visibility. A viewer who sees that target must receive it.
                var projected=session.ProjectPeerCombat(source,visible?replies:
                    replies.Where(p=>p.Opcode is 0x2456 or 0x2069).ToArray());
                if(collector is not null)
                {
                    var tagged=replies.Where(p=>p.Opcode is 0x2451 or 0x2457 or 0x2452 or 0x244E)
                        .Where(p=>ConnectionDiagnostics.GetTag(p) is not null).ToArray();
                    if(tagged.Length>0)
                    {
                        var outputPackets=projected.ToArray();
                        foreach(var original in tagged)
                        {
                            var tag=ConnectionDiagnostics.GetTag(original)!;
                            int index=Array.FindIndex(outputPackets,p=>p.Opcode==original.Opcode);
                            int originalCount=original.Opcode==0x2452&&original.Payload.Length>=5?original.Payload.Span[4]:0;
                            int projectedCount=index>=0&&original.Opcode==0x2452&&outputPackets[index].Payload.Length>=5?
                                outputPackets[index].Payload.Span[4]:0;
                            int now=actors.NowTenths(source.MapId);
                            var context=At(null,now) with {TraceId=tag.Context.TraceId,ParentEventId=tag.Context.ParentEventId};
                            var data=new Dictionary<string,object?>{{"map_tick",now},{"caster_handle",source.Identity.Handle},
                                {"observer_handle",session.Handle},{"targets_selected",projectedCount},{"targets_excluded",originalCount-projectedCount}};
                            Guid? parent=collector.RecordDecision(DiagnosticDecision.SkillProjection,DiagnosticComponent.Zone,context,
                                reason:index<0?DiagnosticReason.NotVisible:null,opcode:original.Opcode,data:data);
                            if(index>=0)
                            {
                                // The same packet object may be sent to multiple
                                // viewers. Create only a metadata wrapper, not a byte copy.
                                var p=outputPackets[index];
                                var copy=new FiestaPacket(p.Opcode,p.Payload);
                                ConnectionDiagnostics.Tag(copy,new(context with {ParentEventId=parent??context.ParentEventId},data));
                                outputPackets[index]=copy;
                            }
                        }
                        projected=outputPackets;
                    }
                }
                if(projected.Count!=0)Queue(projected);
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {packetDiagnostic?.Invoke("MapGameplay: peer projection failure="+e.GetType().Name);lifetime.Cancel();}
        }
        async Task SubscribeAsync()
        {
            int id=session.CurrentMapId;
            if(collector is not null)ConnectionDiagnostics.SetMap(zone,id,actors.DiagnosticEpoch(id),actors.NowTenths(id));
            subscription=await actors.SubscribeAsync(id,OnTick,token,OnPeerCombat,OnMovementPulse,OnPeerMovementChanged,OnMobMotionChanged);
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
                            if(character is null||!WorldCharacterOptions.TryReply(character,session,packet,out reply))
                                return new WorldStep(new(GameplayTransportEnd.UnsupportedWorldPacket,packet.Opcode),null);
                        }
                        WorldCharacterOptions.DiagnoseGameplay(packet,packetDiagnostic);
                        return new WorldStep(null,reply);
                    },token);
                    if(step.End is not null)
                    {
                        if(step.End.End==GameplayTransportEnd.UnsupportedWorldPacket)
                            collector?.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.WorldManager,
                                ConnectionDiagnostics.Context(world,packet),
                                NativeOpcodeNames.Find(packet.Opcode) is null?DiagnosticGap.UNKNOWN_OPCODE:DiagnosticGap.KNOWN_UNIMPLEMENTED,
                                DiagnosticReason.NoHandler,packet.Opcode);
                        return step.End;
                    }
                    if(WorldCharacterOptions.IsDeferredRead(packet))
                        collector?.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.WorldManager,
                            ConnectionDiagnostics.Context(world,packet),
                            DiagnosticGap.KNOWN_UNIMPLEMENTED,DiagnosticReason.NoHandler,packet.Opcode);
                    if(step.Reply is not null)await world.WritePacketAsync(step.Reply,token);
                    worldRead=world.ReadPacketAsync(token).AsTask();
                }
                if(zoneRead.IsCompleted)
                {
                    var packet=await zoneRead;
                    packetDiagnostic?.Invoke($"ZoneGameplay: event=PacketReceived; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}");
                    int sourceMap=session.CurrentMapId;
                    // Query the kernel outside the map actor, only on the owned Zone socket.
                    var latencySample=ZoneTcpLatency.Sample(zone);
                    long latencySampleTime=actors.MovementNowMilliseconds;
                    var step=await actors.InvokeAsync(sourceMap,()=>
                    {
                        AdvanceMovement(sourceMap,actors.MovementNowMilliseconds);
                        int now=actors.NowTenths(sourceMap);
                        var context=collector is null?null:At(packet,now);
                        if(latencySample is {} sample)
                        {
                            movement.ObserveLatency(sample,latencySampleTime);
                            if(context is not null)collector?.RecordDecision(DiagnosticDecision.MovementLatency,DiagnosticComponent.Zone,context,
                                data:new Dictionary<string,object?>{{"tcp_rtt_us",sample.RoundTripUs},{"tcp_min_rtt_us",sample.MinimumRoundTripUs},
                                    {"movement_history_window_ms",movement.HistoryWindowMilliseconds}});
                        }
                        var result=HandleZonePacket(packet,session,movement,portals,sightRadius,portalSettings,
                            inventorySettings,()=>now,now,laboratoryAccountId,packetDiagnostic,
                            collector is null?null:note=>collector.Mark(note,DiagnosticComponent.Zone,context));
                        if(context is not null)ObserveRequest(packet,result,context,now);
                        if(result.End is not null)return result;
                        Queue(result.Replies);Broadcast(result.Replies);
                        if(result.Transition is null&&packet.Opcode is 0x2003 or 0x2005 or 0x2012 or 0x2017 or 0x2019)
                            PublishMovementIntent();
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
                            // A cross-zone provider may return an already instrumented
                            // transport. Its true port is not inferred from the old peer.
                            ConnectionDiagnostics.BindSession(zone,session.DiagnosticSessionId);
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
                        WorldLobbyDiagnostic.Report(packetDiagnostic,$"ZoneInitialLoad: event=MapChanged; map_id={transition.Route.MapId}");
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
