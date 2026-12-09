using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Fiesta.Collab.Shn.Crypto;
using FiestaLab.Core;
using FiestaLab.Content;
using FiestaLab.Login;
using FiestaLab.ServerHost;
using FiestaLab.WorldManager;
using FiestaLibReloaded.Networking;

// All clients and ephemeral loopback listeners are owned by this test.
// Endpoint comparison identifies test-owned peers only; it is not production authentication.
// No test admission implementation is distributed.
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
    int firstId;
    using (var listeners = new LocalGameListeners(0, 0, 0))
    {
        Check(new[]{listeners.LoginPort, listeners.WorldPort, listeners.ZonePort}.Distinct().Count()==3,
            "three distinct TCP service endpoints are bound");
        var preparation = await RouNPreparation.LoadAsync(dataDirectory, temporary.FullName,
            listeners.WorldPort, listeners.ZonePort);
        firstId = await Scenario(preparation, listeners, true, AdmissionCase.Authorized);
    }
    using (var listeners = new LocalGameListeners(0, 0, 0))
    {
        var preparation = await RouNPreparation.LoadAsync(dataDirectory, temporary.FullName,
            listeners.WorldPort, listeners.ZonePort);
        int deniedId = await Scenario(preparation, listeners, false, AdmissionCase.UnownedPeer);
        int invalidDataId = await Scenario(preparation, listeners, false, AdmissionCase.InvalidData);
        int secondId = await Scenario(preparation, listeners, false, AdmissionCase.Authorized);
        Check(firstId == deniedId && firstId == invalidDataId && firstId == secondId,
            "restart and refused admissions retain identity; subsequent valid connection succeeds on same host");
    }
    // Same preparation method as the executable's two-map scenario, no network
    // admission or artificial combat statistics. Start at the original gate
    // to isolate portal/population composition from walking across RouN.
    var two = await RouNPreparation.LoadAsync(dataDirectory, Path.Combine(temporary.FullName,"two-map"),
        9110,9011,includeForest:true);
    var rt = two.Runtime;
    int forest = two.ForestMapId ?? throw new Exception("Missing forest");
    Check(rt.World.RegisteredCount==2 && rt.World.LoadedCount==0 && two.Portals is not null &&
          rt.Settings.ResolveMapId("RouCos01")==forest && rt.Settings.ResolveZonePort(forest)==9011,
          "executable preparation registers real forest lazily on the same Zone");
    Check(two.Portals?.RevivePoint?.Invoke(two.MapId)==(two.MapId,new PursuitPoint(4700,5748)) &&
          two.Portals?.RevivePoint?.Invoke(forest)==(forest,new PursuitPoint(8839,13139)),
          "original FieldList regeneration points are used by both registered maps");
    var gate = rt.Data.Npcs.Gates.Single(g=>g.Npc.Map=="RouN" && g.Npc.Argument=="GateRou2");
    var backGate = rt.Data.Npcs.Gates.Single(g=>g.Npc.Map=="RouCos01" && g.Npc.Argument=="GateRouCos011");
    var kit = rt.Data.Characters.Find(1)!;
    var start = rt.Data.Characters.Defaults.Find(1)!;
    var policy = rt.Data.CreationPolicy;
    var look = new CharacterAppearance(0,1,1,policy.FreeHair[0],policy.FreeColors[0],policy.FreeFaces[0]);
    string name = Enumerable.Range(1,100).Select(i=>"LabHero"+i).First(policy.AllowsName);
    int id = rt.Roster.AllocateCharacterId();
    Check(rt.Roster.Create(800,1,0,id,name,two.MapId,gate.Npc.Position,start.Hp,look,kit,0)==Outcome.Ok &&
          rt.Roster.Connect(800,1,0,1,out _)==Outcome.Ok && two.PlacementReports[two.MapId].Spawned==0,
          "assembled town accepts actual starting stats and kit at original gate");
    var townRoute = rt.World.RouteOf(id)!.Value;
    rt.World.Tick(0);
    var prompt = rt.Roster.BeginOwnedPortal(800,1,townRoute,gate.Npc.RowId,two.Portals!.Access);
    Check(prompt.Outcome==Outcome.Ok && rt.Roster.ConfirmOwnedPortal(800,1,townRoute,
          prompt.Prompt!.Value.Id,true,two.Portals.Access,out _)==Outcome.Ok,
          "assembled gate uses original portal and authoritative access");
    var forestRoute = rt.World.RouteOf(id)!.Value;
    Check(forestRoute.MapId==forest && rt.World.Capture(forestRoute).Position==gate.Link.Arrival &&
          two.PlacementReports[forest].Spawned==660 && two.PlacementReports[forest].Failures.Count==0,
          "actual forest loaded with all 660 supported original monsters");
    var mobs = rt.Roster.CaptureOwnedVisibleMobs(800,1,forestRoute,10000)!;
    Check(mobs.Count>0 && rt.Roster.CombatLoadout(forestRoute.Identity) is { } loadout &&
          loadout.Stats.Level==1 && loadout.Inventory.Cells.Any(c=>c.ItemId==kit.WeaponId && c.Box==8) &&
          rt.Data.InventoryItems!.Find(kit.WeaponId) is {MinPhysical:>=0,MaxPhysical:>=0},
          "visible monsters and current original class/weapon profile are available");
    Check(rt.Roster.Disconnect(800,1,forestRoute)==Outcome.Ok && rt.World.PlayerCount==0 &&
          rt.Roster.SavedCharacter(800,1,0) is { } forestSave && forestSave.MapId==forest,
          "actual destination and original inventory persist");
    Check(rt.Roster.Connect(800,1,0,2,out var reentered)==Outcome.Ok &&
          reentered!.Value.MapId==forest && rt.Roster.CombatLoadout(reentered.Value.Identity) is not null &&
          rt.Roster.Disconnect(800,1,reentered.Value)==Outcome.Ok,
          "reconnection can restore a character in the populated map");
    Console.WriteLine($"{count} unified host checks passed");
    if (count != 31) throw new InvalidOperationException("Unexpected check count");
}
finally { temporary.Delete(recursive: true); }

async Task<int> Scenario(RouNPreparation preparation, LocalGameListeners listeners, bool create,
    AdmissionCase admission)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var ct = deadline.Token;
    using var loginPeer = BoundPeer();
    using var worldPeer = BoundPeer();
    using var zonePeer = BoundPeer();
    using var unownedPeer = BoundPeer();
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
    FiestaConnection Transport(TcpClient accepted, TcpClient expected)
    {
        if (!Equals(accepted.Client.RemoteEndPoint, expected.Client.LocalEndPoint))
            throw new InvalidOperationException("Unexpected test-owned transport");
        return new FiestaConnection(accepted.GetStream());
    }
    var host = runtime.Sessions.RunLocalAsync(listeners, login, 1, fixture, accountId,
        socket => Transport(socket, loginPeer),
        socket => Transport(socket, worldPeer),
        (socket, entry, _) =>
        {
            lobby.TrySetResult(entry);
            // Only admit the exact peer owned by this test. No general network admission.
            return ValueTask.FromResult<FiestaConnection?>(
                Equals(socket.Client.RemoteEndPoint, zonePeer.Client.LocalEndPoint)
                    ? new FiestaConnection(socket.GetStream()) : null);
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
        await loginPeer.ConnectAsync(IPAddress.Loopback, listeners.LoginPort, ct);
        using var lp = new FiestaConnection(loginPeer.GetStream());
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
            BinaryPrimitives.ReadUInt16LittleEndian(selected.Payload.Span[17..]) == listeners.WorldPort,
            "owned synthetic Login selects world and returns a reservation");

        await worldPeer.ConnectAsync(IPAddress.Loopback, listeners.WorldPort, ct);
        using var wp = new FiestaConnection(worldPeer.GetStream());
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
        var selectedPeer = admission == AdmissionCase.UnownedPeer ? unownedPeer : zonePeer;
        await selectedPeer.ConnectAsync(IPAddress.Loopback, listeners.ZonePort, ct);
        var entry = await lobby.Task.WaitAsync(ct);
        Check(entry.Reservation.MapId == preparation.MapId &&
            BinaryPrimitives.ReadUInt16LittleEndian(link.Payload.Span[16..]) == listeners.ZonePort,
            "character selection routes to the actual RouN field");

        if (admission == AdmissionCase.UnownedPeer)
        {
            Check(await host == GameSessionResult.ZoneUnavailable && !entered.Task.IsCompleted &&
                runtime.World.PlayerCount == 0 && !entry.Session.IsZoneLoaded &&
                entry.Session.ListCharacters().Count == 0,
                "unexpected Zone peer denied before map entry; lobby session closed");
            return entry.Reservation.CharacterId;
        }
        using var zp = new FiestaConnection(zonePeer.GetStream());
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
        if (admission == AdmissionCase.InvalidData)
            request[22] = request[22] == (byte)'0' ? (byte)'1' : (byte)'0';
        await Send(zp, 0x1801, request);
        if (admission == AdmissionCase.InvalidData)
        {
            Check(await host == GameSessionResult.ZoneRejected && !entered.Task.IsCompleted &&
                runtime.World.PlayerCount == 0 && !entry.Session.IsZoneLoaded &&
                entry.Session.ListCharacters().Count == 0,
                "owned Zone peer with mismatched data denied; lobby session closed");
            return entry.Reservation.CharacterId;
        }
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

static TcpClient BoundPeer()
{
    var peer = new TcpClient(AddressFamily.InterNetwork);
    try
    {
        peer.Client.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return peer;
    }
    catch { peer.Dispose(); throw; }
}

enum AdmissionCase { Authorized, UnownedPeer, InvalidData }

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
