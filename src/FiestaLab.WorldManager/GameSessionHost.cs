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
    MobCatalog Mobs, int SightRadius);

public enum GameSessionResult
{
    LoginRejected, WorldUnavailable, WorldRejected,
    ZoneUnavailable, ZoneRejected, ZoneLoadFailed, Completed
}

/// <summary>
/// Serial lifetime owner for one Login -> World -> Zone session. The caller supplies
/// configured transports and a genuine session security provider. In particular,
/// acceptAuthorizedZone MUST establish the Zone peer independently of its map-login
/// fields or data checksums. There is deliberately no default peer authenticator.
/// Local listeners may be supplied by the caller; no security provider is implemented.
/// </summary>
public sealed class GameSessionHost(AccountCharacterRoster roster, GameSessionSettings settings)
{
    private readonly WorldTransferStore transfers = new();
    private readonly GameSessionSettings configuration = settings;
    private WorldSessions? manager;
    private int running;

    /// <summary>Bind the existing serial orchestration to actual accepted TCP peers.
    /// The caller owns the listeners and supplies session-specific security, framing
    /// and independent Zone admission. Nothing here provides an authentication fallback.</summary>
    public async Task<GameSessionResult> RunLocalAsync(LocalGameListeners listeners,
        LoginSession login, ushort seed, ISecurityAdmissionProvider security, long accountId,
        Func<System.Net.Sockets.TcpClient, FiestaConnection> createLoginTransport,
        Func<System.Net.Sockets.TcpClient, FiestaConnection> createWorldTransport,
        Func<System.Net.Sockets.TcpClient, WorldLobbyEntry, CancellationToken, ValueTask<FiestaConnection?>> admitZone,
        Func<FiestaConnection, FiestaConnection, WorldSessions.Session, CombatRoute, CancellationToken, Task> runGameplay,
        CancellationToken ct)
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
                    zoneSocket = await listeners.AcceptZoneAsync(token);
                    return await admitZone(zoneSocket, entry, token);
                },
                runGameplay, ct);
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
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(loginConnection);
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(security);
        ArgumentNullException.ThrowIfNull(acceptWorld);
        ArgumentNullException.ThrowIfNull(acceptAuthorizedZone);
        ArgumentNullException.ThrowIfNull(runGameplay);
        if (Interlocked.CompareExchange(ref running, 1, 0) != 0)
            throw new InvalidOperationException("The serial game session host is already in use.");
        try
        {
            using var ownedLogin = loginConnection;
            var worldManager = manager ??= new WorldSessions(transfers, roster, configuration.World.Number);
            if (!await login.RunWorldSelectionAsync(ownedLogin, seed, security, accountId,
                    configuration.World, configuration.WorldPort, transfers, ct))
                return GameSessionResult.LoginRejected;

            using var worldDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            worldDeadline.CancelAfter(TimeSpan.FromSeconds(30));
            using var world = await acceptWorld(worldDeadline.Token);
            if (world is null) return GameSessionResult.WorldUnavailable;
            var lobby = await WorldLobbyTransport.RunAsync(world, worldManager,
                configuration.ResolveProfile, configuration.Characters, configuration.CreationPolicy,
                configuration.AllocateCharacterId, configuration.ResolveMapId,
                configuration.ResolveZonePort, ct);
            if (lobby is null) return GameSessionResult.WorldRejected;
            try
            {
                using var zoneDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                zoneDeadline.CancelAfter(TimeSpan.FromSeconds(30));
                using var zone = await acceptAuthorizedZone(lobby, zoneDeadline.Token);
                if (zone is null) return GameSessionResult.ZoneUnavailable;
                var entry = await zone.ReadPacketAsync(zoneDeadline.Token);
                if (lobby.Session.AdmitZoneEntry(lobby.Reservation, entry, configuration.Integrity,
                        lobby.Reservation.MapId, out var route) != Outcome.Ok || route is null)
                    return GameSessionResult.ZoneRejected;
                if (!await ZoneInitialTransport.ExchangeAsync(zone, lobby.Session, route.Value,
                        configuration.ResolveMapName, configuration.Skills, configuration.Attributes,
                        configuration.Npcs, configuration.Mobs, configuration.SightRadius, ct))
                    return GameSessionResult.ZoneLoadFailed;

                // Both transports remain owned and open throughout the caller's serial gameplay loop.
                await runGameplay(world, zone, lobby.Session, route.Value, ct);
                return GameSessionResult.Completed;
            }
            finally
            {
                // Saving uses the session's current route (including any successful transfer).
                // Never silently report success if persistence/close failed.
                if (lobby.Session.Close() != Outcome.Ok)
                    throw new InvalidOperationException("Game session could not be closed and saved.");
            }
        }
        finally { Volatile.Write(ref running, 0); }
    }
}
