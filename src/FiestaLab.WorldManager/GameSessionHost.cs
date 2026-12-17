using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.Login;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record GameSessionSettings(
    LoginWorld World, ushort WorldPort,
    Func<OwnedCharacter, AvatarPresentation?> ResolveProfile,
    CharacterStarterCatalog Characters, CharacterCreationPolicy CreationPolicy,
    Func<int> AllocateCharacterId, Func<string, int?> ResolveMapId,
    Func<int, ushort?> ResolveZonePort, ZoneDataIntegrity Integrity,
    Func<int, string?> ResolveMapName, StarterSkillCatalog Skills,
    Func<InitialItemCell, byte[]?> Attributes, NpcPortalCatalog Npcs,
    MobCatalog Mobs, int SightRadius)
{
    public ActionViewCatalog? ActionViews { get; init; }
}

public enum GameSessionResult
{
    LoginRejected, WorldUnavailable, WorldRejected,
    ZoneUnavailable, ZoneRejected, ZoneLoadFailed, Completed
}

/// <summary>
/// Lifetime owner for Login -> World -> Zone sessions. The caller supplies
/// configured transports and a genuine session security provider. In particular,
/// acceptAuthorizedZone MUST establish the Zone peer independently of its map-login
/// fields or data checksums. There is deliberately no default peer authenticator.
/// Local listeners may be supplied by the caller; no security provider is implemented.
/// </summary>
public sealed class GameSessionHost
{
    private readonly WorldTransferStore transfers=new();
    private readonly GameSessionSettings configuration;
    private readonly WorldSessions manager;
    public GameSessionHost(AccountCharacterRoster roster,GameSessionSettings settings)
    {
        configuration=settings;
        manager=new WorldSessions(transfers,roster,settings.World.Number,actionViews:settings.ActionViews);
    }

    public ValueTask<bool> RunRegisteredLoginAsync(FiestaConnection connection,LoginSession login,ushort seed,
        ISecurityAdmissionProvider security,CancellationToken ct)
        =>login.RunRegisteredWorldSelectionAsync(connection,seed,security,configuration.World,configuration.WorldPort,transfers,ct);

    /// <summary>Bind the existing serial orchestration to actual accepted TCP peers.
    /// The caller owns the listeners and supplies session-specific security, framing
    /// and independent Zone admission. Nothing here provides an authentication fallback.</summary>
    public async Task<GameSessionResult> RunLocalAsync(LocalGameListeners listeners,
        LoginSession login, ushort seed, ISecurityAdmissionProvider security, long accountId,
        Func<System.Net.Sockets.TcpClient, FiestaConnection> createLoginTransport,
        Func<System.Net.Sockets.TcpClient, FiestaConnection> createWorldTransport,
        Func<System.Net.Sockets.TcpClient, WorldLobbyEntry, CancellationToken, ValueTask<FiestaConnection?>> admitZone,
        Func<FiestaConnection, FiestaConnection, WorldSessions.Session, CombatRoute, CancellationToken, Task> runGameplay,
        CancellationToken ct, Action<string>? transitionDiagnostic = null)
    {
        ArgumentNullException.ThrowIfNull(listeners);
        ArgumentNullException.ThrowIfNull(security);
        ArgumentNullException.ThrowIfNull(createLoginTransport);
        ArgumentNullException.ThrowIfNull(createWorldTransport);
        ArgumentNullException.ThrowIfNull(admitZone);
        ArgumentNullException.ThrowIfNull(runGameplay);
        if (listeners.WorldPort != configuration.WorldPort)
            throw new ArgumentException("World listener does not match advertised endpoint.");
        using var loginSocket = await listeners.AcceptLoginAsync(ct);
        using var loginConnection = createLoginTransport(loginSocket);
        System.Net.Sockets.TcpClient? worldSocket = null, zoneSocket = null;
        try
        {
            return await RunAsync(loginConnection, login, seed, security, accountId,
                async token =>
                {
                    worldSocket = await listeners.AcceptWorldAsync(token);
                    return createWorldTransport(worldSocket);
                },
                async (entry, token) =>
                {
                    if (configuration.ResolveZonePort(entry.Reservation.MapId) != listeners.ZonePort)
                        return null;
                    zoneSocket?.Dispose();
                    zoneSocket = await listeners.AcceptZoneAsync(token);
                    return await admitZone(zoneSocket, entry, token);
                },
                runGameplay, ct, transitionDiagnostic);
        }
        finally
        {
            zoneSocket?.Dispose();
            worldSocket?.Dispose();
        }
    }

    public async Task<GameSessionResult> RunAsync(FiestaConnection loginConnection,
        LoginSession login, ushort seed, ISecurityAdmissionProvider security, long accountId,
        Func<CancellationToken, ValueTask<FiestaConnection?>> acceptWorld,
        Func<WorldLobbyEntry, CancellationToken, ValueTask<FiestaConnection?>> acceptAuthorizedZone,
        Func<FiestaConnection, FiestaConnection, WorldSessions.Session, CombatRoute, CancellationToken, Task> runGameplay,
        CancellationToken ct, Action<string>? transitionDiagnostic = null)
    {
        ArgumentNullException.ThrowIfNull(loginConnection);
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(security);
        ArgumentNullException.ThrowIfNull(acceptWorld);
        ArgumentNullException.ThrowIfNull(acceptAuthorizedZone);
        ArgumentNullException.ThrowIfNull(runGameplay);
        var diagnosticLock = new object();
        void Report(string message)
        {
            if (transitionDiagnostic is null) return;
            lock (diagnosticLock)
            {
                try { transitionDiagnostic(message); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
            }
        }
        try
        {
            using var ownedLogin = loginConnection;
            if (!await login.RunWorldSelectionAsync(ownedLogin, seed, security, accountId,
                    configuration.World, configuration.WorldPort, transfers, ct))
            {
                Report("GameSession: phase=Login; end=LoginRejected");
                return GameSessionResult.LoginRejected;
            }

            using var worldDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            worldDeadline.CancelAfter(TimeSpan.FromSeconds(30));
            Report("GameSession: phase=WorldAccept; event=Waiting");
            FiestaConnection? acceptedWorld;
            try { acceptedWorld = await acceptWorld(worldDeadline.Token); }
            catch (OperationCanceledException)
            {
                Report(ct.IsCancellationRequested ? "GameSession: phase=WorldAccept; end=Cancelled" :
                    worldDeadline.IsCancellationRequested ? "GameSession: phase=WorldAccept; end=DeadlineExpired" :
                    "GameSession: phase=WorldAccept; end=OperationCancelled");
                throw;
            }
            catch
            {
                Report("GameSession: phase=WorldAccept; end=Error");
                throw;
            }
            using var world = acceptedWorld;
            if (world is null)
            {
                Report("GameSession: phase=WorldAccept; end=WorldUnavailable");
                return GameSessionResult.WorldUnavailable;
            }
            Report("GameSession: phase=WorldAccept; event=Connected");
            return await RunWorldAsync(world,seed,acceptAuthorizedZone,runGameplay,ct,transitionDiagnostic);
        }
        finally { /* The Login and accepted World transports are owned by this scope. */ }
    }

    // Independent World accept loop: the ticket itself selects the account.
    public async Task<GameSessionResult> RunWorldAsync(FiestaConnection world,ushort seed,
        Func<WorldLobbyEntry,CancellationToken,ValueTask<FiestaConnection?>> acceptAuthorizedZone,
        Func<FiestaConnection,FiestaConnection,WorldSessions.Session,CombatRoute,CancellationToken,Task> runGameplay,
        CancellationToken ct,Action<string>? transitionDiagnostic=null,MapActorRuntime? actors=null)
    {
        var diagnosticGate=new object();
        void Report(string message)
        {
            lock(diagnosticGate)WorldLobbyDiagnostic.Report(transitionDiagnostic,message);
        }
        var worldManager=manager;
        using var ownedWorld=world;

            WorldLobbyEntry? lobby;
            try
            {
                lobby = await WorldLobbyTransport.RunAsync(world, worldManager,
                    configuration.ResolveProfile, configuration.Characters, configuration.CreationPolicy,
                    configuration.AllocateCharacterId, configuration.ResolveMapId,
                    configuration.ResolveZonePort, seed, ct, transitionDiagnostic);
            }
            catch (OperationCanceledException)
            {
                Report(ct.IsCancellationRequested ? "GameSession: phase=WorldLobby; end=Cancelled" :
                    "GameSession: phase=WorldLobby; end=LocalCancellation");
                throw;
            }
            catch
            {
                Report("GameSession: phase=WorldLobby; end=Error");
                throw;
            }
            if (lobby is null)
            {
                Report("GameSession: phase=WorldLobby; end=WorldRejected");
                return GameSessionResult.WorldRejected;
            }
            Report("GameSession: phase=WorldLobby; event=Completed");
            var activeSession = lobby.Session;
            try
            {
            while (true)
            {
            // Immutable snapshot of the exact selected local character; the loading
            // reader does not access or mutate the simulation on another thread.
            using var loadLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var stopWorldRead = CancellationTokenSource.CreateLinkedTokenSource(loadLifetime.Token);
            Task? worldLoading = null;
            async Task StopWorldReader()
            {
                stopWorldRead.Cancel();
                if (worldLoading is not null) await worldLoading;
            }
            try
            {
                var character = lobby.Session.ListCharacters().Single(c =>
                    c.CharacterId == lobby.Reservation.CharacterId && c.Slot == lobby.Reservation.Slot);
                worldLoading = WorldLoadingTransport.RunAsync(world, character, lobby.Session, stopWorldRead.Token,
                    loadLifetime.Token, loadLifetime.Cancel, Report);
                using var zoneDeadline = CancellationTokenSource.CreateLinkedTokenSource(loadLifetime.Token);
                zoneDeadline.CancelAfter(TimeSpan.FromSeconds(30));
                string phase = "Provider";
                bool initialLoadDeadlineExpired = false;
                try
                {
                    Report("ZoneEntry: phase=Provider; event=Waiting");
                    using var zone = await acceptAuthorizedZone(lobby, zoneDeadline.Token);
                    if (zone is null)
                    {
                        Report("ZoneEntry: phase=Provider; end=Unavailable");
                        return GameSessionResult.ZoneUnavailable;
                    }
                    // A returned transport is not independent proof of authentication.
                    Report("ZoneEntry: phase=Provider; event=TransportReturned");
                    ConnectionDiagnostics.BindSession(zone,lobby.Session.DiagnosticSessionId);
                    phase = "MapLoginRead";
                    Report("ZoneEntry: phase=MapLoginRead; event=Waiting");
                    var entry = await zone.ReadPacketAsync(zoneDeadline.Token);
                    Report($"ZoneEntry: phase=MapLoginRead; event=PacketReceived; opcode=0x{entry.Opcode:X4}; length={entry.Payload.Length}");
                    phase = "MapLoginValidation";
                    // Keep the existing admission checks atomic; do not expose
                    // field values, individual identity checks or checksum matches.
                    (Outcome Result,CombatRoute? Route) Admit()
                    {
                        var result=lobby.Session.AdmitZoneEntry(lobby.Reservation,entry,configuration.Integrity,
                            lobby.Reservation.MapId,out var accepted);
                        return (result,accepted);
                    }
                    var admission=actors is null?Admit():await actors.InvokeAsync(lobby.Reservation.MapId,Admit,zoneDeadline.Token);
                    var route=admission.Route;
                    if(admission.Result!=Outcome.Ok||route is null)
                    {
                        Report("ZoneEntry: phase=MapLoginValidation; end=Rejected");
                        return GameSessionResult.ZoneRejected;
                    }
                    Report("ZoneEntry: phase=MapLoginValidation; event=Completed");
                    phase = "InitialLoad";
                    Report("ZoneEntry: phase=InitialLoad; event=Waiting");
                    Report($"ZoneEntry: phase=InitialLoad; event=DeadlineConfigured; timeoutSeconds={ZoneInitialTransport.InitialLoadTimeoutSeconds}");
                    if (!await ZoneInitialTransport.ExchangeAsync(zone, lobby.Session, route.Value,
                            configuration.ResolveMapName, configuration.Skills, configuration.Attributes,
                            configuration.Npcs, configuration.Mobs, configuration.SightRadius, loadLifetime.Token,
                            () => initialLoadDeadlineExpired = true, Report,actors))
                    {
                        Report("ZoneEntry: phase=InitialLoad; end=LoadFailed");
                        return GameSessionResult.ZoneLoadFailed;
                    }
                    // Stop and observe the loading reader before gameplay takes
                    // ownership. The framing adapter retains any partial read.
                    await StopWorldReader();
                    Report("ZoneEntry: phase=InitialLoad; event=Completed");
                    phase = "Gameplay";

                    // Both transports remain owned and open throughout the caller's serial gameplay loop.
                    await runGameplay(world, zone, lobby.Session, route.Value, ct);
                    if (!activeSession.ConsumeLobbyReturn())
                        return GameSessionResult.Completed;
                }
                catch (OperationCanceledException) when (phase != "Gameplay")
                {
                    string reason = ct.IsCancellationRequested ? "Cancelled" :
                        (phase == "InitialLoad" ? initialLoadDeadlineExpired : zoneDeadline.IsCancellationRequested)
                            ? "DeadlineExpired" : "OperationCancelled";
                    Report($"ZoneEntry: phase={phase}; end={reason}");
                    throw;
                }
                catch (EndOfStreamException) when (phase != "Gameplay")
                {
                    Report($"ZoneEntry: phase={phase}; end=PeerClosed");
                    throw;
                }
                catch (IOException) when (phase != "Gameplay")
                {
                    Report($"ZoneEntry: phase={phase}; end=TransportError");
                    throw;
                }
                catch (System.Net.Sockets.SocketException) when (phase != "Gameplay")
                {
                    Report($"ZoneEntry: phase={phase}; end=TransportError");
                    throw;
                }
                catch (Exception) when (phase != "Gameplay")
                {
                    Report($"ZoneEntry: phase={phase}; end=Error");
                    throw;
                }
            }
            finally
            {
                await StopWorldReader();
            }
            // Zone has been disposed, and all old gameplay readers observed.
            // Reuse the already authenticated World socket without redeeming a ticket again.
            Report("GameSession: phase=WorldLobby; event=Returned");
            lobby = await WorldLobbyTransport.RunAsync(world, worldManager,
                configuration.ResolveProfile, configuration.Characters, configuration.CreationPolicy,
                configuration.AllocateCharacterId, configuration.ResolveMapId,
                configuration.ResolveZonePort, seed, ct, transitionDiagnostic, resumedSession: activeSession);
            if (lobby is null) return GameSessionResult.Completed;
            }
            }
            finally
            {
                int activeMap=activeSession.CurrentMapId;
                var closed=actors is null||activeMap==0?activeSession.Close():
                    await actors.InvokeAsync(activeMap,activeSession.Close,CancellationToken.None);
                if(closed!=Outcome.Ok)throw new InvalidOperationException("Game session could not be closed and saved.");
            }
    }
}
