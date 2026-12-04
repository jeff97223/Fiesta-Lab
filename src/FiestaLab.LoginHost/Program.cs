using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FiestaLab.Login;
using FiestaLibReloaded.Networking;

// M026: deliberately bounded to the version exchange already observed on NA2016.
// No live XTrap provider exists yet; never admit a client or issue a world ticket.
if (args.Length != 1 || args[0] != "--version-diagnostic")
{
    Console.WriteLine("Fiesta Lab LoginHost: live authentication unavailable.");
    Console.WriteLine("Explicit local diagnostic: --version-diagnostic");
    return 2;
}

var password = Encoding.ASCII.GetBytes(RandomNumberGenerator.GetHexString(32));
LocalTestAccount account;
try { account = new LocalTestAccount("unprovisioned-diagnostic", password); }
finally { CryptographicOperations.ZeroMemory(password); }
var session = new LoginSession(new LoginVersionGate("10022024000000"), new LoginAccountGate(account));

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var listener = new TcpListener(IPAddress.Loopback, 9010);
try
{
    listener.Start(1);
    Console.WriteLine("Listening on 127.0.0.1:9010 (one session, version only).");
    using var client = await listener.AcceptTcpClientAsync(stop.Token);
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
    deadline.CancelAfter(TimeSpan.FromSeconds(10));
    using var connection = new FiestaConnection(client.GetStream(), new VersionOnlyCipher(), NullCipher.Instance);
    var result = await session.RunAsync(connection, 1, null, deadline.Token);
    Console.WriteLine("Login diagnostic result: " + result);
    return result == LoginSessionResult.SecurityUnavailable ? 0 : 1;
}
catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
{
    Console.Error.WriteLine("Diagnostic stopped: " + ex.GetType().Name);
    return 1;
}
finally { listener.Stop(); }

// Only the 66-byte prefix verified by the earlier M026 diagnostic is supported.
// This is not a full Fiesta cipher; deliberately rejects any other exchange.
sealed class VersionOnlyCipher : IFiestaStreamCipher
{
    private bool used;
    private static readonly byte[] Prefix =
        Convert.FromHexString("59694A941194858C8805CBA09ECD583A365B1A6A16FEBDDF9402F82196C8E99EF7BFBD CFCDB27A009F4022FC11F90C2E12FBA7740A7D78401E2CA02D06CBA8B97EEF".Replace(" ", ""));
    public void Transform(Span<byte> data)
    {
        if (used || data.Length != Prefix.Length)
            throw new InvalidDataException("Only the initial version frame is supported.");
        used = true;
        for (int i = 0; i < data.Length; i++) data[i] ^= Prefix[i];
    }
}
