using System.Net.Sockets;
using FiestaLab.Login;
using FiestaLibReloaded.Networking;
using FiestaLab.Content;
using FiestaLab.Diagnostics;

namespace FiestaLab.WorldManager;

/// <summary>Permanent independent accept loops. Login issues tickets, World
/// redeems them, Zone routes only an independently authenticated identity.</summary>
public static class MultiSessionTcpHost
{
    public static async Task RunAsync(LocalGameListeners listeners,GameSessionHost sessions,
        LoginSession login,ushort seed,Func<ISecurityAdmissionProvider?> createLoginProvider,
        Func<IZoneAdmissionProvider?> createZoneProvider,Func<TcpClient,FiestaConnection> loginTransport,
        Func<TcpClient,FiestaConnection> worldTransport,
        Func<FiestaConnection,FiestaConnection,WorldSessions.Session,CombatRoute,CancellationToken,Task> gameplay,
        MapActorRuntime actors,CancellationToken ct,Action<string>? diagnostic=null,Action<Exception>? failure=null,
        DiagnosticCollector? collector=null)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=lifetime.Token;
        var broker=new ZonePeerBroker(createZoneProvider,collector,listeners.ZonePort);

        async Task Login(TcpClient peer)
        {
            var id=ConnectionDiagnostics.Open(collector,DiagnosticComponent.Login,listeners.LoginPort);
            using(peer)
            using(var connection=loginTransport(peer))
            {
                ConnectionDiagnostics.Attach(connection,collector,DiagnosticComponent.Login,listeners.LoginPort,Guid.NewGuid(),id);
                var provider=createLoginProvider();
                if(provider is null)
                {
                    WorldLobbyDiagnostic.Report(diagnostic,"LoginPeer: phase=Admission; event=ProviderUnavailable");
                    return;
                }
                await sessions.RunRegisteredLoginAsync(connection,login,seed,provider,token);
            }
        }
        async Task World(TcpClient peer)
        {
            var id=ConnectionDiagnostics.Open(collector,DiagnosticComponent.WorldManager,listeners.WorldPort);
            using(peer)
            using(var connection=worldTransport(peer))
            {
                ConnectionDiagnostics.Attach(connection,collector,DiagnosticComponent.WorldManager,listeners.WorldPort,connectionId:id);
                await sessions.RunWorldAsync(connection,seed,broker.WaitAsync,gameplay,token,diagnostic,actors);
            }
        }
        async Task Zone(TcpClient peer)
        {
            var id=ConnectionDiagnostics.Open(collector,DiagnosticComponent.Zone,listeners.ZonePort);
            if(!await broker.RouteAsync(peer,token,id))
            {
                WorldLobbyDiagnostic.Report(diagnostic,"ZonePeer: phase=Admission; event=PeerRejected");
                peer.Dispose();
            }
        }
        async Task AcceptLoop(string component,Func<CancellationToken,ValueTask<TcpClient>> accept,Func<TcpClient,Task> handle)
        {
            var pending=new HashSet<Task>();
            async Task Serve(TcpClient peer)
            {
                WorldLobbyDiagnostic.Report(diagnostic,component+": phase=Accept; event=PeerAccepted");
                try{await handle(peer);}
                catch(OperationCanceledException) when(token.IsCancellationRequested){peer.Dispose();}
                catch(Exception e) when(e is not OutOfMemoryException)
                {
                    peer.Dispose();failure?.Invoke(e);
                }
                finally{WorldLobbyDiagnostic.Report(diagnostic,component+": phase=Session; event=PeerFinished");}
            }
            try
            {
                while(!token.IsCancellationRequested)
                {
                    // Observe completed peer tasks before accepting the next socket.
                    foreach(var task in pending.Where(t=>t.IsCompleted).ToArray())
                    {await task;pending.Remove(task);}
                    var peer=await accept(token);
                    pending.Add(Serve(peer));
                }
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){}
            finally
            {
                lifetime.Cancel();
                await Task.WhenAll(pending);
            }
        }
        var loops=new[]{AcceptLoop("LoginPeer",listeners.AcceptLoginAsync,Login),
            AcceptLoop("WorldPeer",listeners.AcceptWorldAsync,World),AcceptLoop("ZonePeer",listeners.AcceptZoneAsync,Zone)};
        try{await Task.WhenAny(loops);lifetime.Cancel();}
        finally{lifetime.Cancel();await Task.WhenAll(loops);}
    }

    private sealed class ZonePeerBroker(Func<IZoneAdmissionProvider?> createProvider,DiagnosticCollector? collector,ushort port)
    {
        private sealed record Pending(ZoneAdmissionContext Identity,
            TaskCompletionSource<FiestaConnection?> Completion,Guid SessionId);
        private readonly object gate=new();
        private readonly Dictionary<ZoneAdmissionContext,Pending> waiting=new();
        private TaskCompletionSource changed=new(TaskCreationOptions.RunContinuationsAsynchronously);

        private void Signal()
        {
            var previous=changed;
            changed=new(TaskCreationOptions.RunContinuationsAsynchronously);
            previous.TrySetResult();
        }
        public async ValueTask<FiestaConnection?> WaitAsync(WorldLobbyEntry lobby,CancellationToken ct)
        {
            var identity=new ZoneAdmissionContext(lobby.Session.AccountId,lobby.Session.WorldNumber,
                lobby.Reservation.CharacterId,lobby.Reservation.MapId);
            var pending=new Pending(identity,new(TaskCreationOptions.RunContinuationsAsynchronously),lobby.Session.DiagnosticSessionId);
            lock(gate)
            {
                if(!waiting.TryAdd(identity,pending))return null;
                Signal();
            }
            bool delivered=false;
            try
            {
                var result=await pending.Completion.Task.WaitAsync(ct);
                delivered=true;
                return result;
            }
            finally
            {
                lock(gate)
                {
                    waiting.Remove(identity);
                    pending.Completion.TrySetCanceled();
                    if(!delivered&&pending.Completion.Task.IsCompletedSuccessfully)
                        pending.Completion.Task.Result?.Dispose();
                    Signal();
                }
            }
        }
        private async Task<Pending?> FindAsync(ZoneAdmissionContext? identity,CancellationToken ct)
        {
            while(true)
            {
                Task notify;
                lock(gate)
                {
                    if(identity is not null)
                    {
                        if(waiting.TryGetValue(identity,out var exact)&&!exact.Completion.Task.IsCompleted)return exact;
                    }
                    else
                    {
                        var available=waiting.Values.Where(p=>!p.Completion.Task.IsCompleted).ToArray();
                        if(available.Length==1)return available[0];
                        if(available.Length>1)return null; // legacy provider cannot distinguish expected peers
                    }
                    notify=changed.Task;
                }
                await notify.WaitAsync(ct);
            }
        }
        public async Task<bool> RouteAsync(TcpClient peer,CancellationToken ct,Guid? connectionId)
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var token=timeout.Token;
            var provider=createProvider();
            if(provider is null)return false;
            FiestaConnection? transport=null;
            bool handedOff=false;
            try
            {
                Pending? pending;
                if(provider is IRoutedZoneAdmissionProvider routed)
                {
                    var admitted=await routed.AuthenticateRoutedAsync(peer,token);
                    if(admitted is null)return false;
                    transport=admitted.Transport;
                    pending=await FindAsync(admitted.Identity,token);
                }
                else
                {
                    // Existing providers remain valid for a single pending reservation.
                    // Never guess an identity or retry authentication on consumed bytes.
                    pending=await FindAsync(null,token);
                    if(pending is null)return false;
                    transport=await provider.AuthenticateAsync(peer,pending.Identity,token);
                }
                token.ThrowIfCancellationRequested();
                if(transport is null||pending is null)return false;
                lock(gate)
                {
                    if(!waiting.TryGetValue(pending.Identity,out var current)||!ReferenceEquals(current,pending))
                        return false;
                    ConnectionDiagnostics.Attach(transport,collector,DiagnosticComponent.Zone,port,pending.SessionId,connectionId);
                    ZoneTcpLatency.Attach(transport,peer.Client);
                    handedOff=pending.Completion.TrySetResult(transport);
                    Signal();
                    return handedOff;
                }
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){return false;}
            finally{if(!handedOff)transport?.Dispose();}
        }
    }
}
