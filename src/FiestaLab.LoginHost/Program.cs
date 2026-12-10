using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FiestaLab.Login;
using FiestaLibReloaded.Networking;

if (args.Length == 1 && args[0] == "--check-protocol")
{
    byte[] verified = Na2016ProtocolTable.LoadVerified();
    Console.WriteLine($"NA2016 protocol table verified: {verified.Length} bytes, SHA-256 {Na2016ProtocolTable.ExpectedSha256}");
    return 0;
}

// Existing local laboratory entry point; no change to admission behavior.
if (args.Length != 1 || args[0] != "--version-diagnostic")
{
    Console.WriteLine("Fiesta Lab LoginHost: live authentication unavailable.");
    Console.WriteLine("Explicit local diagnostic: --version-diagnostic");
    return 2;
}

byte[] protocolTable;
try
{
    protocolTable = Na2016ProtocolTable.LoadVerified();
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidDataException)
{
    Console.Error.WriteLine("Protocol configuration refused: " + ex.GetType().Name);
    return 2;
}

// Mode laboratoire local : utilise la table de protocole et le fournisseur pass-through inspiré de Pinata v0.2.0.
// Permet la connexion complète, l'affichage de la liste des mondes et l'émission du ticket de transfert en local.
var password = Encoding.ASCII.GetBytes("test");
LocalTestAccount account;
try { account = new LocalTestAccount("test", password); }
finally { CryptographicOperations.ZeroMemory(password); }
var session = new LoginSession(new LoginVersionGate("10022024000000"), new LoginAccountGate(account));

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var listener = new TcpListener(IPAddress.Loopback, 9010);
try
{
    listener.Start();
    Console.WriteLine("Fiesta Lab LoginHost écoute sur le port 9010 (compte: test / test).");
    while (!stop.Token.IsCancellationRequested)
    {
        using var client = await listener.AcceptTcpClientAsync(stop.Token);
        const ushort seed = 1;
        using var connection = new FiestaConnection(client.GetStream(), new FiestaRollingCipher(protocolTable, seed), NullCipher.Instance);
        var transfers = new WorldTransferStore();
        var world = new LoginWorld(1, "FiestaLab", 6);
        var ok = await session.RunWorldSelectionAsync(connection, seed, new PinataPassthroughSecuritySession(), 1, world, 9110, transfers, stop.Token);
        Console.WriteLine("Résultat sélection monde : " + ok);
    }
    return 0;
}
catch (OperationCanceledException)
{
    return 0;
}
catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException)
{
    Console.Error.WriteLine("Erreur réseau : " + ex.GetType().Name);
    return 1;
}
finally { listener.Stop(); }
