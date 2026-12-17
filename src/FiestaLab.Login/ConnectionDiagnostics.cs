using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using FiestaLab.Diagnostics;
using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

/// <summary>Adapter at the pinned framing boundary. Packet bytes never cross
/// into Diagnostics. No observer is installed when diagnostics are absent.</summary>
public static class ConnectionDiagnostics
{
    private sealed class State(DiagnosticCollector collector,DiagnosticComponent component,int localPort,Guid id)
    {
        internal readonly DiagnosticCollector Collector=collector;
        internal readonly DiagnosticComponent Component=component;
        internal readonly int Port=localPort;
        internal readonly Guid Id=id;
        internal readonly object Gate=new();
        internal long Index;
        internal SessionBinding? Binding;
        internal DiagnosticContext? Map;
    }
    private sealed record SessionBinding(Guid Id);
    public sealed record PacketTag(DiagnosticContext Context,IReadOnlyDictionary<string,object?>? Data);
    private sealed class TagHolder {internal PacketTag? Tag;}
    private static readonly ConditionalWeakTable<FiestaConnection,State> Connections=new();
    private static readonly ConditionalWeakTable<FiestaPacket,TagHolder> Tags=new();
    public static Guid? Open(DiagnosticCollector? collector,DiagnosticComponent component,int localPort)
    {
        if(collector is null)return null;
        var id=Guid.NewGuid();
        collector.RecordConnectionOpened(component,id,localPort);
        return id;
    }
    public static void Attach(FiestaConnection connection,DiagnosticCollector? collector,DiagnosticComponent component,
        int localPort,Guid? sessionId=null,Guid? connectionId=null)
    {
        if(collector is null)return;
        if(!Connections.TryGetValue(connection,out var state))
        {
            state=new(collector,component,localPort,connectionId??Open(collector,component,localPort)!.Value);
            Connections.Add(connection,state);
            var captured=state;
            connection.PacketObserved=(received,packet)=>
            {
                // Both directions can complete concurrently. Serialize only
                // this tiny metadata publication per socket, no I/O/wait on queue.
                lock(captured.Gate)
                {
                    var binding=Volatile.Read(ref captured.Binding);
                    var current=Volatile.Read(ref captured.Map);
                    var tag=received?null:GetTag(packet);
                    var context=tag?.Context??current;
                    Guid? trace=received?Guid.NewGuid():context?.TraceId;
                    var eventId=captured.Collector.RecordPacket(captured.Component,captured.Id,binding?.Id,captured.Port,
                        ++captured.Index,received,packet.Opcode,packet.Payload.Length,trace,context?.ParentEventId,
                        context?.MapId,context?.MapEpoch,tag?.Data,
                        mobMotion:!received&&captured.Component==DiagnosticComponent.Zone&&IsMobMotion(packet));
                    if(received)Tag(packet,new(new(captured.Id,binding?.Id,captured.Port,trace,eventId,
                        current?.MapId,current?.MapEpoch,current?.MapTick),null));
                }
            };
        }
        if(sessionId is Guid id)BindSession(connection,id);
    }
    private static bool IsMobMotion(FiestaPacket packet) =>
        // The owned map allocator reserves 1–7999 for mobs; the same ACT
        // opcodes are also emitted for players, so opcode alone is insufficient.
        ((packet.Opcode is 0x2018 or 0x201A)&&packet.Payload.Length==22||
         packet.Opcode==0x2013&&packet.Payload.Length==10)&&
        BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span) is >=1 and <=7999;

    public static Guid? SessionId(FiestaConnection connection)=>
        Connections.TryGetValue(connection,out var state)?Volatile.Read(ref state.Binding)?.Id:null;
    public static DiagnosticCollector? Collector(FiestaConnection connection)=>
        Connections.TryGetValue(connection,out var state)?state.Collector:null;
    public static DiagnosticContext Context(FiestaConnection connection,FiestaPacket? request=null)
    {
        var tag=request is null?null:GetTag(request);
        if(!Connections.TryGetValue(connection,out var state))return tag?.Context??new();
        var current=Volatile.Read(ref state.Map);
        return new(state.Id,Volatile.Read(ref state.Binding)?.Id,state.Port,tag?.Context.TraceId,
            tag?.Context.ParentEventId,current?.MapId,current?.MapEpoch,current?.MapTick);
    }
    public static void SetMap(FiestaConnection connection,int mapId,long epoch,int tick)
    {
        if(Connections.TryGetValue(connection,out var state))
            Volatile.Write(ref state.Map,new DiagnosticContext(MapId:mapId,MapEpoch:epoch,MapTick:tick));
    }
    public static PacketTag? GetTag(FiestaPacket packet)=>
        Tags.TryGetValue(packet,out var holder)?Volatile.Read(ref holder.Tag):null;
    public static void Tag(FiestaPacket packet,PacketTag tag)=>Volatile.Write(ref Tags.GetValue(packet,_=>new TagHolder()).Tag,tag);
    public static FiestaPacket CopyTag(FiestaPacket source,FiestaPacket target)
    {
        if(GetTag(source) is {} tag)Tag(target,tag);
        return target;
    }
    public static void BindSession(FiestaConnection connection,Guid sessionId)
    {
        if(!Connections.TryGetValue(connection,out var state))return;
        var previous=Interlocked.CompareExchange(ref state.Binding,new SessionBinding(sessionId),null);
        if(previous is null)state.Collector.RecordSessionBinding(state.Component,state.Id,sessionId,state.Port);
    }
}
