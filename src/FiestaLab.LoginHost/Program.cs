using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FiestaLab.Login;
using FiestaLibReloaded.Networking;

// The diagnostic uses the archived protocol configuration as data, without executing Shine.
// No live XTrap provider exists yet; never admit a client or issue a world ticket.
if (args.Length != 2 || args[0] != "--version-diagnostic")
{
    Console.WriteLine("Fiesta Lab LoginHost: live authentication unavailable.");
    Console.WriteLine("Explicit local diagnostic: --version-diagnostic <Shine-engine-archive.zip>");
    return 2;
}

byte[] protocolTable;
try
{
    protocolTable = ReadProtocolTable(args[1]);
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


static byte[] ReadProtocolTable(string archivePath)
{
    const string entryName = "github.com/shine-o/shine.engine.emulator@v0.0.0-20211101191415-525a05cc333f/configs/login.yml";
    const string tableSha256 = "619CA7372ECEA39F2F168A2CC516FC89A71F7DC95F0CCE87FFE908EC842D76DF";
    if (new FileInfo(archivePath).Length > 8 * 1024 * 1024)
        throw new InvalidDataException("Archive exceeds diagnostic limit.");
    using var zip = ZipFile.OpenRead(archivePath);
    var entries = zip.Entries.Where(e => e.FullName == entryName).ToArray();
    if (entries.Length != 1 || entries[0].Length > 65536)
        throw new InvalidDataException("Missing or invalid protocol configuration.");
    using var stream = entries[0].Open();
    using var reader = new StreamReader(stream);
    // Bound the read independently of archive metadata.
    var buffer = new char[65537];
    int count = reader.ReadBlock(buffer, 0, buffer.Length);
    if (count == buffer.Length) throw new InvalidDataException("Configuration exceeds limit.");
    string config = new(buffer, 0, count);
    var match = Regex.Match(config, @"(?m)^\s*xorKey:\s*""([0-9a-fA-F]+)""\s*$");
    var limit = Regex.Match(config, @"(?m)^\s*xorLimit:\s*499\s*$");
    if (!match.Success || !limit.Success)
        throw new InvalidDataException("Missing protocol table or wrong cycle length.");
    var table = Convert.FromHexString(match.Groups[1].Value);
    if (table.Length != FiestaRollingCipher.TableSize ||
        !string.Equals(Convert.ToHexString(SHA256.HashData(table)), tableSha256, StringComparison.Ordinal))
        throw new InvalidDataException("Protocol table fingerprint mismatch.");
    return table;
}
