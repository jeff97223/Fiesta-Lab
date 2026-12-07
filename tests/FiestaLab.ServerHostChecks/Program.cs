using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Fiesta.Collab.Shn.Crypto;
using FiestaLab.Core;
using FiestaLab.Login;
using FiestaLab.ServerHost;
using FiestaLab.WorldManager;
using FiestaLibReloaded.Networking;

// All three peer pairs are owned and preconnected by this test. No retail client,
// admission fallback, public listener or test security implementation is distributed.
if (args.Length != 1) throw new ArgumentException("Expected reviewed Shine fixture directory");
string dataDirectory = Path.GetFullPath(args[0]);
var temporary = Directory.CreateTempSubdirectory("fiestalab-server-flow-");
int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException("FAIL: " + description);
    count++;
    Console.WriteLine("PASS: " + description);
}

try
{
    int firstId = await Scenario(true);
    int secondId = await Scenario(false);
    Check(firstId == secondId, "restart retains the same character identity");
    Console.WriteLine($"{count} unified host checks passed");
}
finally { temporary.Delete(recursive: true); }

async Task<int> Scenario(bool create)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var ct = deadline.Token;
    using var loginPair = await OwnedPair.OpenAsync(ct);
    using var worldPair = await OwnedPair.OpenAsync(ct);
    using var zonePair = await OwnedPair.OpenAsync(ct);
    var preparation = await RouNPreparation.LoadAsync(dataDirectory, temporary.FullName, worldPair.Port, zonePair.Port);
    var runtime = preparation.Runtime;
    const long accountId = 707;
    const string accountName = "runtimefixture";
    const string version = "fixture-version";
    const string password = "test-only-password";
    var login = new LoginSession(new LoginVersionGate(version),
        new LoginAccountGate(new LocalTestAccount(accountName, Encoding.ASCII.GetBytes(password))));
    var fixture = new OwnedFixtureSecurity();
    var lobby = new TaskCompletionSource<WorldLobbyEntry>(TaskCreationOptions.RunContinuationsAsynchronously);
    var entered = new TaskCompletionSource<CombatRouteAndPosition>(TaskCreationOptions.RunContinuationsAsynchronously);
    var gameplay = new TaskCompletionSource<GameplayTransportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
    var host = runtime.Sessions.RunAsync(loginPair.Server, login, 1, fixture, accountId,
        _ => ValueTask.FromResult<FiestaConnection?>(worldPair.Server),
        (entry, _) =>
        {
            // The test already owns this exact connected peer; this callback is not
            // an authenticator for any other connection and is absent from ServerHost.
            lobby.TrySetResult(entry);
            return ValueTask.FromResult<FiestaConnection?>(zonePair.Server);
        },
        async (w, z, session, route, token) =>
        {
            entered.TrySetResult(new(route.CharacterId, route.MapId, session.ZonePosition(), session.IsZoneLoaded));
            int tick = 0;
            var result = await ZoneGameplayTransport.RunAsync(w, z, session, 10000, 500,
                () => tick++, now => { _ = runtime.World.Tick(now); }, token);
            gameplay.TrySetResult(result);
        }, ct);

    async Task Send(FiestaConnection peer, ushort opcode, byte[] payload) =>
        await peer.WritePacketAsync(new FiestaPacket(opcode, payload), ct);
    async Task<FiestaPacket> Expect(FiestaConnection peer, ushort opcode)
    {
        var p = await peer.ReadPacketAsync(ct);
        if (p.Opcode != opcode) throw new InvalidDataException($"Expected {opcode:X4}, received {p.Opcode:X4}");
        return p;
    }
    async Task<List<FiestaPacket>> Until(FiestaConnection peer, ushort final)
    {
        var list = new List<FiestaPacket>();
        for (int i = 0; i < 128; i++)
        {
            var p = await peer.ReadPacketAsync(ct);
            list.Add(p);
            if (p.Opcode == final) return list;
        }
        throw new InvalidDataException("Expected terminal packet absent");
    }

    try
    {
        var lp = loginPair.Peer;
        var wp = worldPair.Peer;
        var zp = zonePair.Peer;
        await Expect(lp, 0x0807);
        byte[] versionBytes = new byte[64];
        Encoding.ASCII.GetBytes(version).CopyTo(versionBytes, 0);
        await Send(lp, 0x0C65, versionBytes);
        await Expect(lp, 0x0C67);
        byte[] account = new byte[316];
        Encoding.ASCII.GetBytes(accountName).CopyTo(account, 0);
        Encoding.ASCII.GetBytes(password).CopyTo(account, 260);
        await Send(lp, 0x0C5A, account);
        await Send(lp, 0x0C04, fixture.TestReply());
        await Expect(lp, 0x0C05);
        await Expect(lp, 0x0C0A);
        await Send(lp, 0x0C0B, new byte[] {1});
        var selected = await Expect(lp, 0x0C0C);
        Check(selected.Payload.Length == 83 && selected.Payload.Span[0] == 6 &&
            BinaryPrimitives.ReadUInt16LittleEndian(selected.Payload.Span[17..]) == worldPair.Port,
            "owned synthetic Login selects world and returns a reservation");

        byte[] worldRequest = new byte[320];
        Encoding.ASCII.GetBytes(accountName).CopyTo(worldRequest, 0);
        selected.Payload.Span[19..].CopyTo(worldRequest.AsSpan(256));
        await Send(wp, 0x0C0F, worldRequest);
        var list = await Expect(wp, 0x0C14);
        Check(list.Payload.Span[2] == (create ? 0 : 1), "shared store opens the expected persisted roster");
        var policy = runtime.Data.CreationPolicy;
        string name = Enumerable.Range(1, 100).Select(i => "LabHero" + i).First(policy.AllowsName);
        if (create)
        {
            byte[] avatar = new byte[25];
            Encoding.ASCII.GetBytes(name).CopyTo(avatar, 1);
            avatar[21] = 5; avatar[22] = policy.FreeHair[0];
            avatar[23] = policy.FreeColors[0]; avatar[24] = policy.FreeFaces[0];
            await Send(wp, 0x1401, avatar);
            await Expect(wp, 0x1406);
        }
        else
        {
            Check(BinaryPrimitives.ReadUInt32LittleEndian(list.Payload.Span[3..]) ==
                runtime.Roster.List(accountId, 1).Single().CharacterId, "reloaded avatar list matches the saved identity");
        }
        await Send(wp, 0x1001, new byte[] {0});
        if (create)
        {
            await Expect(wp, 0x1110);
            await Send(wp, 0x1111, new byte[] {1});
        }
        var link = await Expect(wp, 0x1003);
        await Expect(wp, 0x7032); await Expect(wp, 0x7033); await Expect(wp, 0x7034);
        var entry = await lobby.Task.WaitAsync(ct);
        Check(entry.Reservation.MapId == preparation.MapId &&
            BinaryPrimitives.ReadUInt16LittleEndian(link.Payload.Span[16..]) == zonePair.Port,
            "character selection routes to the actual RouN field");

        // Test-side data comparison, independently reproduced from reviewed files.
        byte[] request = new byte[22 + ZoneEntryCodec.ChecksumBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(request, entry.Reservation.WorldHandle);
        Encoding.ASCII.GetBytes(name).CopyTo(request, 2);
        int offset = 22;
        foreach (string file in ZoneDataIntegrity.RequiredFiles)
        {
            byte[] raw = File.ReadAllBytes(Path.Combine(dataDirectory, file));
            byte[] body = raw[36..];
            new ShnCrypto().Crypt(body, 0, body.Length);
            body.CopyTo(raw, 36);
            Encoding.ASCII.GetBytes(Convert.ToHexString(MD5.HashData(raw)).ToLowerInvariant()).CopyTo(request, offset);
            offset += 32;
        }
        await Send(zp, 0x1801, request);
        var initial = await Until(zp, 0x1802);
        await Send(zp, 0x1803, Array.Empty<byte>());
        var postLoad = await Until(zp, 0x245F);
        var loaded = await entered.Task.WaitAsync(ct);
        var start = runtime.Data.Characters.Defaults.Find(1)!;
        Check(initial[0].Opcode == 0x1038 &&
            BinaryPrimitives.ReadUInt32LittleEndian(initial[0].Payload.Span) == loaded.Id &&
            loaded.Map == preparation.MapId && loaded.Loaded &&
            loaded.Position == new PursuitPoint(start.X, start.Y) &&
            postLoad.Any(p => p.Opcode == 0x1C09) && runtime.World.PlayerCount == 1,
            "owned synthetic peer reaches actual RouN with original position and NPC projection");
        await Send(wp, 0xFFFF, Array.Empty<byte>());
        var ended = await gameplay.Task.WaitAsync(ct);
        Check(ended.End == GameplayTransportEnd.UnsupportedWorldPacket &&
            await host == GameSessionResult.Completed && runtime.World.PlayerCount == 0 &&
            runtime.Roster.SavedCharacter(accountId, 1, 0) is { } saved &&
            saved.CharacterId == loaded.Id && saved.MapId == preparation.MapId,
            "session closes and saves the real field binding");
        return loaded.Id;
    }
    finally
    {
        deadline.Cancel();
        if (!host.IsCompleted)
        {
            try { await host; } catch (OperationCanceledException) { }
        }
    }
}

sealed record CombatRouteAndPosition(int Id, int Map, PursuitPoint? Position, bool Loaded);

sealed class OwnedFixtureSecurity : ILoginSecuritySession
{
    private readonly byte[] fixture = RandomNumberGenerator.GetBytes(16);
    public ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct) =>
        ValueTask.FromResult<ReadOnlyMemory<byte>?>(fixture.ToArray());
    public bool VerifyResponse(ReadOnlyMemory<byte> response) =>
        CryptographicOperations.FixedTimeEquals(response.Span, fixture);
    public byte[] TestReply() => new[] { (byte)fixture.Length }.Concat(fixture).ToArray();
}

sealed class OwnedPair : IDisposable
{
    private readonly TcpClient serverSocket, peerSocket;
    public FiestaConnection Server { get; }
    public FiestaConnection Peer { get; }
    public ushort Port { get; }

    private OwnedPair(TcpClient server, TcpClient peer, ushort port)
    {
        serverSocket = server; peerSocket = peer; Port = port;
        Server = new FiestaConnection(server.GetStream());
        Peer = new FiestaConnection(peer.GetStream());
    }

    public static async Task<OwnedPair> OpenAsync(CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        var peer = new TcpClient(AddressFamily.InterNetwork);
        TcpClient? server = null;
        try
        {
            listener.Start(1);
            ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
            await peer.ConnectAsync(IPAddress.Loopback, port, ct);
            server = await listener.AcceptTcpClientAsync(ct);
            if (!Equals(server.Client.RemoteEndPoint, peer.Client.LocalEndPoint))
                throw new InvalidOperationException("Not the owned test peer");
            return new OwnedPair(server, peer, port);
        }
        catch { server?.Dispose(); peer.Dispose(); throw; }
        finally { listener.Stop(); }
    }

    public void Dispose()
    {
        Server.Dispose(); Peer.Dispose(); serverSocket.Dispose(); peerSocket.Dispose();
    }
}
