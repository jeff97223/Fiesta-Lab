using FiestaLab.Login;
using System.Security.Cryptography;
using System.Net;
using System.Net.Sockets;
using FiestaLibReloaded.Networking;

// Actual TCP sockets on loopback; synthetic payloads only. Not a Fiesta login server.
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var ct = timeout.Token;
var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start(1);
int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    count++;
}
bool Equal(FiestaPacket a, FiestaPacket b) =>
    a.Opcode == b.Opcode && a.Payload.Span.SequenceEqual(b.Payload.Span);
try
{
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    using var client = new TcpClient(AddressFamily.InterNetwork);
    await client.ConnectAsync(IPAddress.Loopback, port, ct);
    using var accepted = await listener.AcceptTcpClientAsync(ct);
    using var serverStream = accepted.GetStream();
    using var clientStream = client.GetStream();
    using var server = new FiestaConnection(serverStream, NullCipher.Instance);
    using var peer = new FiestaConnection(clientStream, NullCipher.Instance);
    Check(accepted.Connected && client.Connected, "real local TCP connection");
    var shortPacket = new FiestaPacket(0x12AB, new byte[] {1,2,3});
    await peer.WritePacketAsync(shortPacket, ct);
    var received = await server.ReadPacketAsync(ct);
    Check(Equal(shortPacket, received), "short client to server frame");
    await server.WritePacketAsync(received, ct);
    Check(Equal(received, await peer.ReadPacketAsync(ct)), "server to client round trip");
    var extended = new FiestaPacket(0x1234, Enumerable.Range(0,510).Select(i => (byte)(i%251)).ToArray());
    byte[] wire = extended.ToBytes();
    var pending = server.ReadPacketAsync(ct).AsTask();
    await clientStream.WriteAsync(wire.AsMemory(0,1),ct);
    await clientStream.WriteAsync(wire.AsMemory(1,2),ct);
    await clientStream.WriteAsync(wire.AsMemory(3,19),ct);
    await clientStream.WriteAsync(wire.AsMemory(22),ct);
    Check(Equal(extended, await pending), "extended length frame split across writes");
    var both = shortPacket.ToBytes().Concat(extended.ToBytes()).ToArray();
    await clientStream.WriteAsync(both,ct);
    var first = await server.ReadPacketAsync(ct);
    var second = await server.ReadPacketAsync(ct);
    Check(Equal(first,shortPacket) && Equal(second,extended), "two consecutive frames in one write");
    await clientStream.WriteAsync(new byte[]{4,0xAB,0x12,0x42},ct);
    client.Client.Shutdown(SocketShutdown.Send);
    bool rejected = false;
    try { _ = await server.ReadPacketAsync(ct); }
    catch (EndOfStreamException) { rejected = true; }
    Check(rejected, "truncated TCP frame fails closed");
}
finally { listener.Stop(); }
// Deterministic interruption after part of an extended header or body.
// The next serial reader must receive the complete original frame.
foreach (int split in new[] { 1, 5 })
{
    var expected = new FiestaPacket(0x4567, new byte[300]);
    using var pause = new CancellationTokenSource();
    using var stream = new PauseOnceStream(expected.ToBytes(), split, pause);
    using var connection = new FiestaConnection(stream, NullCipher.Instance);
    bool interrupted = false;
    try { _ = await connection.ReadPacketAsync(pause.Token); }
    catch (OperationCanceledException) when (pause.IsCancellationRequested) { interrupted = true; }
    Check(interrupted && Equal(expected, await connection.ReadPacketAsync(ct)),
        "serial reader resumes interrupted frame at byte " + split);
}
// M026: synthetic directional transform, independent of any game cipher.
using (var wire = new MemoryStream(new byte[] {3,0xAB ^ 0x55,0x12 ^ 0x55,0x42 ^ 0x55}, writable: false))
using (var connection = new FiestaConnection(wire, new DiagnosticCipher(), NullCipher.Instance))
{
    var packet = await connection.ReadPacketAsync(ct);
    Check(packet.Opcode == 0x12AB && packet.Payload.Span.SequenceEqual(new byte[] {0x42}), "inbound transform");
}
using (var wire = new MemoryStream())
using (var connection = new FiestaConnection(wire, new DiagnosticCipher(), NullCipher.Instance))
{
    await connection.WritePacketAsync(new FiestaPacket(0x12AB, new byte[] {0x42}), ct);
    Check(wire.ToArray().SequenceEqual(new byte[] {3,0xAB,0x12,0x42}), "outbound remains independent");
}
// Synthetic fixture only; the live XTrap provider remains unavailable.
var gate = new LoginVersionGate("10022024000000");
byte[] versionBody = new byte[64];
System.Text.Encoding.ASCII.GetBytes("10022024000000").CopyTo(versionBody, 0);
var valid = new FiestaPacket(0x0C65, versionBody);
var wrong = new FiestaPacket(0x0C65, new byte[64]);
var truncated = new FiestaPacket(0x0C65, new byte[63]);
var wrongOpcode = new FiestaPacket(0x0C64, versionBody);
async Task<bool> ExerciseGate(FiestaPacket input, VersionGateResult expected,
    Func<CancellationToken, ValueTask<ReadOnlyMemory<byte>?>>? provider,
    byte[]? expectedAck = null)
{
    var acceptor = new TcpListener(IPAddress.Loopback, 0);
    acceptor.Start(1);
    try
    {
        using var remote = new TcpClient(AddressFamily.InterNetwork);
        await remote.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)acceptor.LocalEndpoint).Port, ct);
        using var local = await acceptor.AcceptTcpClientAsync(ct);
        using var session = new FiestaConnection(local.GetStream(), NullCipher.Instance);
        using var peer = new FiestaConnection(remote.GetStream(), NullCipher.Instance);
        var pending = gate.ExchangeAsync(session, 1, provider, ct).AsTask();
        var seed = await peer.ReadPacketAsync(ct);
        if (!Equal(seed, new FiestaPacket(0x0807, new byte[] {1,0}))) return false;
        await peer.WritePacketAsync(input, ct);
        if (await pending != expected) return false;
        if (expectedAck != null)
            return Equal(await peer.ReadPacketAsync(ct), new FiestaPacket(0x0C67, expectedAck));
        session.Dispose();
        return await remote.GetStream().ReadAsync(new byte[1].AsMemory(), ct) == 0;
    }
    finally { acceptor.Stop(); }
}
var calls = 0;
ValueTask<ReadOnlyMemory<byte>?> SyntheticChallenge(CancellationToken _)
{
    calls++;
    return ValueTask.FromResult<ReadOnlyMemory<byte>?>(new ReadOnlyMemory<byte>(new byte[] {0xA1,0xB2}));
}
Check(await ExerciseGate(wrong, VersionGateResult.Rejected, SyntheticChallenge) && calls == 0, "wrong version rejected before security provider");
Check(await ExerciseGate(truncated, VersionGateResult.Rejected, SyntheticChallenge) && calls == 0, "invalid version body rejected");
Check(await ExerciseGate(wrongOpcode, VersionGateResult.Rejected, SyntheticChallenge) && calls == 0, "unexpected version opcode rejected");
Check(await ExerciseGate(valid, VersionGateResult.SecurityUnavailable, null), "missing security provider fails closed");
Check(await ExerciseGate(valid, VersionGateResult.SecurityUnavailable, _ => ValueTask.FromResult<ReadOnlyMemory<byte>?>(ReadOnlyMemory<byte>.Empty)), "empty security material rejected");
Check(await ExerciseGate(valid, VersionGateResult.VersionAccepted, SyntheticChallenge, new byte[] {2,0xA1,0xB2}) && calls == 1, "version acceptance frame with synthetic challenge");
// M026: in-memory account fixtures only; never use real account data here.
var testAccount = new LocalTestAccount("fixture", "fixture-password"u8);
var accountGate = new LoginAccountGate(testAccount);
FiestaPacket AccountRequest(string name, string password)
{
    byte[] body = new byte[316];
    System.Text.Encoding.ASCII.GetBytes(name).CopyTo(body, 0);
    System.Text.Encoding.ASCII.GetBytes(password).CopyTo(body, 260);
    return new FiestaPacket(0x0C5A, body);
}
var correct = AccountRequest("fixture", "fixture-password");
var badPassword = AccountRequest("fixture", "not-correct");
var badName = AccountRequest("other", "fixture-password");
var security = new FiestaPacket(0x0C04, new byte[] {2,0xA1,0xB2});
var badSecurity = new FiestaPacket(0x0C04, new byte[] {3,0xA1,0xB2});
Check(testAccount.Matches(correct), "local fixture account matches");
const string ascii32Fixture = "098f6bcd4621d373cade4e832627b4f6";
var ascii32Account = new LocalTestAccount("test", System.Text.Encoding.ASCII.GetBytes(ascii32Fixture));
Check(ascii32Fixture.Length == 32 &&
      ascii32Fixture.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')) &&
      ascii32Fixture.Any(c => c >= 'a' && c <= 'f') &&
      ascii32Account.Matches(AccountRequest("test", ascii32Fixture)),
    "32 lowercase ASCII hex character laboratory fixture accepted by the existing verifier");
Check(!ascii32Account.Matches(AccountRequest("test", "test")) &&
      !ascii32Account.Matches(AccountRequest("test", ascii32Fixture[..31] + "0")) &&
      !ascii32Account.Matches(AccountRequest("test", ascii32Fixture.ToUpperInvariant())) &&
      !ascii32Account.Matches(AccountRequest("other", ascii32Fixture)),
    "32 ASCII character laboratory account rejects incorrect credentials and uppercase variant");
Check(new LoginAccountGate(ascii32Account).Evaluate(VersionGateResult.VersionAccepted,
      AccountRequest("test", ascii32Fixture), security, null) == AccountGateResult.SecurityUnavailable,
    "32 ASCII character laboratory credential does not replace security admission");
Check(!testAccount.Matches(badPassword) && !testAccount.Matches(badName), "wrong local credentials rejected");
Check(!testAccount.Matches(new FiestaPacket(0x0C5A, new byte[315])), "malformed login rejected");
Check(accountGate.Evaluate(VersionGateResult.Rejected, correct, security, null) == AccountGateResult.Rejected, "version gate required");
Check(accountGate.Evaluate(VersionGateResult.VersionAccepted, correct, badSecurity, null) == AccountGateResult.Rejected, "malformed security request rejected");
Check(accountGate.Evaluate(VersionGateResult.VersionAccepted, correct, security, null) == AccountGateResult.SecurityUnavailable, "valid account cannot bypass missing security provider");
// Synthetic provider verifies fixture bytes only; not an XTrap implementation.
Check(accountGate.Evaluate(VersionGateResult.VersionAccepted, correct, security, _ => false) == AccountGateResult.SecurityRejected, "negative security decision denies session");
Check(accountGate.Evaluate(VersionGateResult.VersionAccepted, correct, security, x => x.Span.SequenceEqual(new byte[] {0xA1,0xB2})) == AccountGateResult.Accepted, "synthetic combined decision");
// Assembled session: exercise the observed sequence on synthetic local sockets.
var rejectionDiagnostics = new List<string>();
var assembled = new LoginSession(gate, accountGate, rejectionDiagnostics.Add);
async Task<bool> ExerciseSession(ISecurityAdmissionProvider? provider, FiestaPacket login,
    FiestaPacket request, LoginSessionResult expected)
{
    var acceptor = new TcpListener(IPAddress.Loopback, 0);
    acceptor.Start(1);
    try
    {
        using var remote = new TcpClient(AddressFamily.InterNetwork);
        await remote.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)acceptor.LocalEndpoint).Port, ct);
        using var local = await acceptor.AcceptTcpClientAsync(ct);
        using var session = new FiestaConnection(local.GetStream(), NullCipher.Instance);
        using var peer = new FiestaConnection(remote.GetStream(), NullCipher.Instance);
        var pending = assembled.RunAsync(session, 1, provider, ct).AsTask();
        if (!Equal(await peer.ReadPacketAsync(ct), LoginVersionGate.Seed(1))) return false;
        await peer.WritePacketAsync(valid, ct);
        if (provider is ILoginSecuritySession)
        {
            if (!Equal(await peer.ReadPacketAsync(ct), new FiestaPacket(0x0C67, new byte[] {2,0xA1,0xB2}))) return false;
            await peer.WritePacketAsync(login, ct);
            await peer.WritePacketAsync(request, ct);
        }
        if (await pending != expected) return false;
        session.Dispose();
        return await remote.GetStream().ReadAsync(new byte[1].AsMemory(), ct) == 0;
    }
    finally { acceptor.Stop(); }
}
var fixtureDll = Path.Combine(AppContext.BaseDirectory, "FiestaLab.AdmissionPluginFixture.dll");
string badDll = Path.Combine(Path.GetTempPath(), $"fiesta-admission-{Guid.NewGuid():N}.dll");
var savedPluginPath = Environment.GetEnvironmentVariable(ExternalAdmissionLoader.EnvironmentVariable);
ISecurityAdmissionProvider loaded;
try
{
    foreach (string? path in new[] { null, " ", badDll })
    {
        Environment.SetEnvironmentVariable(ExternalAdmissionLoader.EnvironmentVariable, path);
        var fallback = new ExternalAdmissionLoader().CreateProvider();
        Check(fallback is StrictDenyAdmissionProvider &&
            !await fallback.ValidateSessionAsync("fixture"u8.ToArray()), "missing or empty plugin refuses");
    }
    await File.WriteAllTextAsync(badDll, "not a managed assembly");
    Check(new ExternalAdmissionLoader(badDll).CreateProvider() is StrictDenyAdmissionProvider,
        "corrupt DLL refuses");
    Check(new ExternalAdmissionLoader(typeof(LoginSession).Assembly.Location).CreateProvider() is StrictDenyAdmissionProvider,
        "DLL without a public concrete plugin refuses");
    Environment.SetEnvironmentVariable(ExternalAdmissionLoader.EnvironmentVariable, fixtureDll);
    var loader = new ExternalAdmissionLoader();
    loaded = loader.CreateProvider();
    Check(loader.IsConfigured && loaded is not StrictDenyAdmissionProvider &&
        !ReferenceEquals(loaded, loader.CreateProvider()) &&
        System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(loaded.GetType().Assembly) !=
            System.Runtime.Loader.AssemblyLoadContext.Default &&
        !await loaded.ValidateSessionAsync("fixture"u8.ToArray()),
        "trusted external DLL loads in its own context with fresh session instances");
}
finally
{
    Environment.SetEnvironmentVariable(ExternalAdmissionLoader.EnvironmentVariable, savedPluginPath);
    File.Delete(badDll);
}
Check(await ExerciseSession(null, correct, security, LoginSessionResult.SecurityUnavailable), "assembled session fails closed without security");
Check(await ExerciseSession(new SimulatedLoginSecuritySession(), correct, security, LoginSessionResult.AccountVerified), "assembled synthetic login decision");
Check(rejectionDiagnostics.Count == 0, "accepted session and missing provider emit no credential diagnostic");
Check(await ExerciseSession(new SimulatedLoginSecuritySession(), badPassword, security, LoginSessionResult.AccountRejected), "assembled session rejects wrong credentials");
Check(rejectionDiagnostics.SequenceEqual(new[]{"LoginRejected: password-field width=36; length=11; ascii=printable; hex-case=not-hex; padding=zero; credential redacted"}),
    "rejection diagnostic reports only structural metadata and no received credential");
Check(await ExerciseSession(new SimulatedLoginSecuritySession(), badPassword,
    new FiestaPacket(0x0C04, new byte[]{2,0xA1,0x00}), LoginSessionResult.SecurityRejected) &&
    rejectionDiagnostics.Count == 1, "negative provider decision emits no credential diagnostic");
Check(await ExerciseSession(new SimulatedLoginSecuritySession(), AccountRequest("fixture",new string('A',32)),security,LoginSessionResult.AccountRejected) &&
    await ExerciseSession(new SimulatedLoginSecuritySession(), AccountRequest("fixture",new string('a',32)),security,LoginSessionResult.AccountRejected) &&
    rejectionDiagnostics.Count == 3 &&
    rejectionDiagnostics[1] == "LoginRejected: password-field width=36; length=32; ascii=printable; hex-case=upper; padding=zero; credential redacted" &&
    rejectionDiagnostics[2] == "LoginRejected: password-field width=36; length=32; ascii=printable; hex-case=lower; padding=zero; credential redacted",
    "synthetic hex case classification does not change rejection or reveal credential bytes");
// Candidate NA2016 world-list encoding and server-internal handoff reservations.
var worldList = LoginWorldList.Encode(new LoginWorld[] { new(1, "Enid", 6), new(2, "E bijou", 0) });
var expectedWorlds = new byte[37];
expectedWorlds[0] = 2;
expectedWorlds[1] = 1;
System.Text.Encoding.ASCII.GetBytes("Enid").CopyTo(expectedWorlds, 2);
expectedWorlds[18] = 6;
expectedWorlds[19] = 2;
System.Text.Encoding.ASCII.GetBytes("E bijou").CopyTo(expectedWorlds, 20);
Check(Equal(worldList, new FiestaPacket(0x0C0A, expectedWorlds)), "world list encodes count, fixed names and status");
Check(Equal(LoginWorldList.Encode(Array.Empty<LoginWorld>(), true), new FiestaPacket(0x0C1C, new byte[] {0})), "empty world status refresh");
var ticketClock = new TransferTestClock();
var transfers = new WorldTransferStore(ticketClock);
var identity = new WorldTransferIdentity(1, "fixture", 1);
var ticket = transfers.Issue(identity);
Check(ticket.Length == WorldTransferStore.TicketSize && !transfers.TryRedeem(ticket, "other", 1, out _) &&
    !transfers.TryRedeem(ticket, "fixture", 2, out _), "ticket bound to account and world");
Check(transfers.TryRedeem(ticket, "fixture", 1, out var redeemed) && redeemed == identity &&
    !transfers.TryRedeem(ticket, "fixture", 1, out _), "ticket consumed once");
var expired = transfers.Issue(identity);
ticketClock.Advance(TimeSpan.FromSeconds(30));
Check(!transfers.TryRedeem(expired, "fixture", 1, out _), "expired ticket rejected");
var superseded = transfers.Issue(identity);
var replacement = transfers.Issue(identity);
Check(!transfers.TryRedeem(superseded, "fixture", 1, out _) &&
    transfers.TryRedeem(replacement, "fixture", 1, out _), "new ticket invalidates previous reservation");
// Login to World handoff: synthetic provider and local account, never a retail client.
async Task<bool> ExerciseWorldSelection(ISecurityAdmissionProvider? provider, FiestaPacket login,
    FiestaPacket request, bool expectSuccess, byte? expectedAccountError = null,
    bool holdVerification = false, LoginSession? loginSession = null,
    FiestaPacket? unexpected = null, bool cancelAfterList = false, bool waitForExpiry = false,
    bool exhaustRequests = false)
{
    using var selectionDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(waitForExpiry ? 45 : 15));
    var token = selectionDeadline.Token;
    using var sessionCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
    var handoffs = new WorldTransferStore();
    var acceptor = new TcpListener(IPAddress.Loopback, 0);
    acceptor.Start(1);
    try
    {
        using var remote = new TcpClient(AddressFamily.InterNetwork);
        await remote.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)acceptor.LocalEndpoint).Port, token);
        using var local = await acceptor.AcceptTcpClientAsync(token);
        using var session = new FiestaConnection(local.GetStream(), NullCipher.Instance);
        using var peer = new FiestaConnection(remote.GetStream(), NullCipher.Instance);
        var pending = (loginSession ?? assembled).RunWorldSelectionAsync(session, 1, provider, 42,
            new LoginWorld(1,"Lab",6), 9110, handoffs, sessionCancellation.Token).AsTask();
        if (!Equal(await peer.ReadPacketAsync(token), LoginVersionGate.Seed(1))) return false;
        await peer.WritePacketAsync(valid, token);
        if (provider is ILoginSecuritySession)
        {
            if (!Equal(await peer.ReadPacketAsync(token), new FiestaPacket(0x0C67,new byte[]{2,0xA1,0xB2}))) return false;
            await peer.WritePacketAsync(login, token);
            await peer.WritePacketAsync(request, token);
        }
        if (holdVerification)
        {
            var simulated = (SimulatedLoginSecuritySession)provider!;
            try
            {
                await simulated.VerificationStarted.Task.WaitAsync(token);
                if (pending.IsCompleted || remote.Available != 0) return false;
            }
            finally { simulated.ReleaseVerification(); }
        }
        if (!expectSuccess)
        {
            if (expectedAccountError.HasValue &&
                !Equal(await peer.ReadPacketAsync(token), new FiestaPacket(0x0C09, new byte[] {expectedAccountError.Value, 0})))
                return false;
            return !await pending && await remote.GetStream().ReadAsync(new byte[1].AsMemory(),token)==0;
        }

        if (!Equal(await peer.ReadPacketAsync(token), new FiestaPacket(0x0C05,new byte[]{1})) ||
            !Equal(await peer.ReadPacketAsync(token), LoginWorldList.Encode(new LoginWorld[]{new(1,"Lab",6)}))) return false;
        if (unexpected is not null)
        {
            await peer.WritePacketAsync(unexpected, token);
            return !await pending && await remote.GetStream().ReadAsync(new byte[1].AsMemory(), token) == 0;
        }
        if (cancelAfterList || waitForExpiry)
        {
            if (cancelAfterList) sessionCancellation.Cancel();
            try { _ = await pending; return false; }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return await remote.GetStream().ReadAsync(new byte[1].AsMemory(), token) == 0;
            }
        }
        if (exhaustRequests)
        {
            for (int i = 0; i < 16; i++)
            {
                await peer.WritePacketAsync(new FiestaPacket(0x0C1B, Array.Empty<byte>()), token);
                if (!Equal(await peer.ReadPacketAsync(token), LoginWorldList.Encode(new LoginWorld[]{new(1,"Lab",6)},true))) return false;
            }
            return !await pending && await remote.GetStream().ReadAsync(new byte[1].AsMemory(), token) == 0;
        }
        await peer.WritePacketAsync(new FiestaPacket(0x0C1B,Array.Empty<byte>()),token);
        if (!Equal(await peer.ReadPacketAsync(token),LoginWorldList.Encode(new LoginWorld[]{new(1,"Lab",6)},true))) return false;
        await peer.WritePacketAsync(new FiestaPacket(0x0C0B,new byte[]{99}),token);
        if (!Equal(await peer.ReadPacketAsync(token), new FiestaPacket(0x0C0C,new byte[83]))) return false;
        await peer.WritePacketAsync(new FiestaPacket(0x0C0B,new byte[]{1}),token);
        var selected=await peer.ReadPacketAsync(token);
        var body=selected.Payload.ToArray();
        if (selected.Opcode!=0x0C0C || body.Length!=83 || body[0]!=6 ||
            System.Text.Encoding.ASCII.GetString(body,1,9)!="127.0.0.1" ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(17))!=9110 ||
            !await pending) return false;
        var issued=body[19..];
        return !handoffs.TryRedeem(issued,"other",1,out _) &&
            !handoffs.TryRedeem(issued,"fixture",2,out _) &&
            handoffs.TryRedeem(issued,"fixture",1,out var verified) &&
            verified==new WorldTransferIdentity(42,"fixture",1) &&
            !handoffs.TryRedeem(issued,"fixture",1,out _) &&
            await remote.GetStream().ReadAsync(new byte[1].AsMemory(),token)==0;
    }
    finally { acceptor.Stop(); }
}
Check(await ExerciseWorldSelection(null,correct,security,false),"no world list or ticket without security provider");
Check(await ExerciseWorldSelection(new StrictDenyAdmissionProvider(),correct,security,false),
    "strict default emits no challenge, world list or ticket");
Check(await ExerciseWorldSelection(loaded,correct,security,false),
    "a loaded provider without a Login challenge emits no world list or ticket");
var allowAll = new AllowAllTestAdmissionProvider();
Check(await ExerciseWorldSelection(allowAll,correct,badSecurity,false) && allowAll.Calls == 0,
    "malformed request is refused before a provider can approve");
Check(await ExerciseWorldSelection(new FailingTestAdmissionProvider(),correct,security,false),
    "validation exception refuses without a world list or ticket");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),badPassword,security,false,expectedAccountError:0x45),
    "verified security and incorrect credentials yield account refusal without handoff");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,new FiestaPacket(0x0C04,new byte[]{2,0xA1,0x00}),false),
    "no world handoff after negative security decision");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true),
    "verified local Login sends world list, refresh and one-use account-bound ticket");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),badPassword,
    new FiestaPacket(0x0C04,new byte[]{2,0xA1,0x00}),false),
    "failed security discloses no credential result");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,badSecurity,false),
    "malformed security request yields no world handoff");
using (var simulated = new SimulatedLoginSecuritySession(holdVerification:true))
    Check(await ExerciseWorldSelection(simulated,correct,security,true,holdVerification:true),
        "world handoff waits for the pending verification decision");
var blockedSession = new LoginSession(gate,
    new LoginAccountGate(new LocalTestAccount("fixture", "fixture-password"u8, LocalAccountStatus.Blocked)));
var unavailableSession = new LoginSession(gate,
    new LoginAccountGate(new LocalTestAccount("fixture", "fixture-password"u8, LocalAccountStatus.NotLoginable)));
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,false,
    expectedAccountError:0x47,loginSession:blockedSession),
    "blocked account yields refusal after verified security");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,false,
    expectedAccountError:0x48,loginSession:unavailableSession),
    "unavailable account yields refusal after verified security");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,badSecurity,false,
    loginSession:blockedSession),
    "malformed security discloses no blocked-account status");
// Diagnostics must remain local, metadata-only, and independent of decisions.
var selectionDiagnostics = new List<string>();
var observedLogin = new LoginSession(gate, accountGate, selectionDiagnostics.Add);
var silentLogin = new LoginSession(gate, accountGate);
var unexpectedFixture = new FiestaPacket(0xFFFF, "synthetic-secret-marker"u8.ToArray());
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true,
    loginSession:observedLogin,unexpected:unexpectedFixture) &&
    selectionDiagnostics.SequenceEqual(new[]{"LoginSelection: phase=WorldSelection; end=UnexpectedPacket opcode=0xFFFF length=23"}),
    "unexpected world-selection packet rejected with only opcode and length");
selectionDiagnostics.Clear();
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true,
    loginSession:observedLogin,cancelAfterList:true) &&
    selectionDiagnostics.SequenceEqual(new[]{"LoginSelection: phase=WorldSelection; end=Cancelled"}),
    "caller cancellation remains cancellation with a structural reason");
selectionDiagnostics.Clear();
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true,
    loginSession:observedLogin,waitForExpiry:true) &&
    selectionDiagnostics.SequenceEqual(new[]{"LoginSelection: phase=WorldSelection; end=DeadlineExpired"}),
    "existing 30-second deadline expires without changing behavior");
selectionDiagnostics.Clear();
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true,
    loginSession:observedLogin,exhaustRequests:true) &&
    selectionDiagnostics.SequenceEqual(new[]{"LoginSelection: phase=WorldSelection; end=RequestLimit"}),
    "existing request limit unchanged with exact structural reason");
selectionDiagnostics.Clear();
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true,
    loginSession:observedLogin) &&
    selectionDiagnostics.SequenceEqual(new[]{"LoginSelection: phase=TransferWrite; end=TransferSent"}),
    "successful synthetic transfer logs no ticket or account data");
selectionDiagnostics.Clear();
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,
    new FiestaPacket(0x0C04,new byte[]{2,0xA1,0x00}),false,loginSession:observedLogin) &&
    selectionDiagnostics.SequenceEqual(new[]{"LoginSelection: phase=Authentication; end=SecurityRejected"}),
    "negative provider remains a rejection without a ticket or secret in diagnostic");
Check(await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true,
    loginSession:silentLogin,unexpected:unexpectedFixture) &&
    await ExerciseWorldSelection(new SimulatedLoginSecuritySession(),correct,security,true,
    loginSession:new LoginSession(gate,accountGate,_ => throw new InvalidOperationException("synthetic sink failure"))),
    "disabled or failing diagnostic does not change rejection or transfer");
 // Independent fixture table: exercise rollover and state across multiple frames.
var rollingTable = Enumerable.Range(0, FiestaRollingCipher.TableSize).Select(i => (byte)(i % 251)).ToArray();
var rolling = new FiestaRollingCipher(rollingTable, 498);
byte[] firstPart = { 0x11, 0x22 };
byte[] secondPart = { 0x33, 0x44 };
rolling.Transform(firstPart);
rolling.Transform(secondPart);
Check(firstPart.SequenceEqual(new byte[] { (byte)(0x11 ^ rollingTable[498]), 0x22 }) &&
      secondPart.SequenceEqual(new byte[] { (byte)(0x33 ^ rollingTable[1]), (byte)(0x44 ^ rollingTable[2]) }),
    "rolling transport continues across frame boundaries and wraps");
var inverse = new FiestaRollingCipher(rollingTable, 498);
inverse.Transform(firstPart);
inverse.Transform(secondPart);
Check(firstPart.SequenceEqual(new byte[] { 0x11, 0x22 }) &&
      secondPart.SequenceEqual(new byte[] { 0x33, 0x44 }), "rolling transform reverses with matching initial state");
var isolated = new FiestaRollingCipher(rollingTable, 498);
byte initial = rollingTable[498];
rollingTable[498] ^= 0xFF;
byte[] isolatedByte = { 0 };
isolated.Transform(isolatedByte);
Check(isolatedByte[0] == initial, "connection owns its protocol table and state");
// Native table: verify all bytes independently against the fingerprint recorded in M026.
var native = Na2016ProtocolTable.LoadVerified();
Check(native.Length == 499 &&
      Convert.ToHexString(SHA256.HashData(native)) == "619CA7372ECEA39F2F168A2CC516FC89A71F7DC95F0CCE87FFE908EC842D76DF",
    "embedded native NA2016 table length and SHA-256 match original binaries");
var nativeCipher = new FiestaRollingCipher(native, 0);
byte[] nativeCycle = new byte[499];
nativeCipher.Transform(nativeCycle);
Check(Convert.ToHexString(SHA256.HashData(nativeCycle)) == "619CA7372ECEA39F2F168A2CC516FC89A71F7DC95F0CCE87FFE908EC842D76DF",
    "native transform produces the exact original table over one full cycle");
byte[] nativeNext = new byte[2];
nativeCipher.Transform(nativeNext);
Check(nativeNext.SequenceEqual(native.Take(2)), "native transform wraps after 499 bytes");
var nativeSplit = new FiestaRollingCipher(native, 498);
byte[] nativeHead = new byte[1], nativeTail = new byte[3];
nativeSplit.Transform(nativeHead);
nativeSplit.Transform(nativeTail);
Check(nativeHead[0] == native[498] && nativeTail.SequenceEqual(native.Take(3)),
    "native transform preserves state across chunks at the wrap boundary");
native[0] ^= 0xFF;
Check(Na2016ProtocolTable.LoadVerified().SequenceEqual(nativeCycle),
    "native table loader returns an independent verified copy");
Console.WriteLine($"{count} transport, version, account, session, world handoff and rolling checks passed");
if (count != 75) throw new InvalidOperationException("Unexpected check count");

sealed class PauseOnceStream(byte[] data, int split, CancellationTokenSource pause)
    : MemoryStream(data, writable: false)
{
    private bool interrupted;
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (!interrupted && Position == split)
        {
            interrupted = true;
            pause.Cancel();
            return ValueTask.FromCanceled<int>(pause.Token);
        }
        if (!interrupted) buffer = buffer[..Math.Min(buffer.Length, split - (int)Position)];
        return base.ReadAsync(buffer, ct);
    }
}

sealed class DiagnosticCipher : IFiestaStreamCipher
{
    public void Transform(Span<byte> data)
    {
        for (int i = 0; i < data.Length; i++) data[i] ^= 0x55;
    }
}

// Existing synthetic fixture, test assembly only; not a native security implementation.
// It verifies the test payload rather than unconditionally approving a response.
sealed class SimulatedLoginSecuritySession(bool holdVerification = false) : ILoginSecuritySession, IDisposable
{
    private readonly TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<bool> VerificationStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct) =>
        ValueTask.FromResult<ReadOnlyMemory<byte>?>(new byte[] {0xA1,0xB2});

    public async ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        VerificationStarted.TrySetResult(true);
        if (holdVerification && !await release.Task.WaitAsync(ct)) return false;
        return payload.Span.SequenceEqual(new byte[] {0xA1,0xB2});
    }

    public void ReleaseVerification() => release.TrySetResult(true);
    public void Dispose() => ReleaseVerification();
}

// Internal test double only; never exported from an assembly usable as a plugin.
sealed class AllowAllTestAdmissionProvider : ILoginSecuritySession
{
    public int Calls { get; private set; }

    public ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct) =>
        ValueTask.FromResult<ReadOnlyMemory<byte>?>(new byte[] {0xA1,0xB2});

    public ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        Calls++;
        return ValueTask.FromResult(true);
    }
}

sealed class FailingTestAdmissionProvider : ILoginSecuritySession
{
    public ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct) =>
        ValueTask.FromResult<ReadOnlyMemory<byte>?>(new byte[] {0xA1,0xB2});

    public ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default) =>
        throw new InvalidOperationException("Synthetic failure");
}

sealed class TransferTestClock : TimeProvider
{
    private long timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => timestamp;
    public void Advance(TimeSpan interval) => timestamp += interval.Ticks;
}
