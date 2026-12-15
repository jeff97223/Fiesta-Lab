using System.Runtime.CompilerServices;
using FiestaLab.Diagnostics;
using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

/// <summary>Adapter at the pinned framing boundary. Packet bytes never cross
/// into Diagnostics. No observer is installed when diagnostics are absent.</summary>
public static class ConnectionDiagnostics
{
    private sealed class State(DiagnosticCollector collector,DiagnosticComponent component,int localPort)
    {
        internal readonly DiagnosticCollector Collector=collector;
        internal readonly DiagnosticComponent Component=component;
        internal readonly int Port=localPort;
        internal readonly Guid Id=Guid.NewGuid();
        internal long Index;
        // Atomic reference publication (Guid itself is wider than a machine word).
        internal SessionBinding? Binding;
    }
    private sealed record SessionBinding(Guid Id);
    private static readonly ConditionalWeakTable<FiestaConnection,State> Connections=new();
    public static void Attach(FiestaConnection connection,DiagnosticCollector? collector,DiagnosticComponent component,
        int localPort,Guid? sessionId=null)
    {
        if(collector is null)return;
        if(!Connections.TryGetValue(connection,out var state))
        {
            state=new(collector,component,localPort);
            Connections.Add(connection,state);
            var captured=state;
            connection.PacketObserved=(received,packet)=>
            {
                var binding=Volatile.Read(ref captured.Binding);
                captured.Collector.RecordPacket(captured.Component,captured.Id,binding?.Id,captured.Port,
                    Interlocked.Increment(ref captured.Index),received,packet.Opcode,packet.Payload.Length);
            };
        }
        if(sessionId is Guid id)BindSession(connection,id);
    }
    public static Guid? SessionId(FiestaConnection connection)=>
        Connections.TryGetValue(connection,out var state)?Volatile.Read(ref state.Binding)?.Id:null;
    public static void BindSession(FiestaConnection connection,Guid sessionId)
    {
        if(!Connections.TryGetValue(connection,out var state))return;
        var previous=Interlocked.CompareExchange(ref state.Binding,new SessionBinding(sessionId),null);
        if(previous is null)state.Collector.RecordSessionBinding(state.Component,state.Id,sessionId,state.Port);
    }
}
