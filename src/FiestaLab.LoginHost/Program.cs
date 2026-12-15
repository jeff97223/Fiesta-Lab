using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FiestaLab.Login;
using FiestaLab.Diagnostics;
using FiestaLibReloaded.Networking;

await using var diagnostics=DiagnosticCollector.Start(DiagnosticComponent.LoginHost);
Console.WriteLine("Logs: "+diagnostics.RunDirectory);

if (args.Length == 1 && args[0] == "--check-protocol")
{
    byte[] verified = Na2016ProtocolTable.LoadVerified();
    diagnostics.Emit(DiagnosticSignal.ProtocolVerified,DiagnosticComponent.LoginHost);
    Console.WriteLine($"NA2016 protocol table verified: {verified.Length} bytes, SHA-256 {Na2016ProtocolTable.ExpectedSha256}");
    return 0;
}

// Explicit local diagnostic entry point.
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
    diagnostics.Emit(DiagnosticSignal.ProtocolRefused,DiagnosticComponent.LoginHost);
    Console.Error.WriteLine("Protocol configuration refused: " + ex.GetType().Name);
    return 2;
}

var admissionLoader = new ExternalAdmissionLoader();
if (!admissionLoader.IsConfigured)
{
    diagnostics.Emit(DiagnosticSignal.AdmissionUnavailable,DiagnosticComponent.Login);
    Console.WriteLine("Admission Login refusée par défaut : aucun plugin valide configuré.");
}
// Local laboratory fixture only: the 32 ASCII characters are the test secret.
var password = Encoding.ASCII.GetBytes("098f6bcd4621d373cade4e832627b4f6");
LocalTestAccount account;
try { account = new LocalTestAccount("test", password); }
finally { CryptographicOperations.ZeroMemory(password); }
var session = new LoginSession(new LoginVersionGate("10022024000000"), new LoginAccountGate(account),
        diagnostics.ReportLegacy);

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var listener = new TcpListener(IPAddress.Loopback, 9010);
try
{
    listener.Start();
    diagnostics.Emit(DiagnosticSignal.Listening,DiagnosticComponent.Login,new Dictionary<string,object?>{{"local_port",9010}});
    Console.WriteLine("Fiesta Lab LoginHost écoute sur le port 9010 (compte de laboratoire: test).");
    while (!stop.Token.IsCancellationRequested)
    {
        using var client = await listener.AcceptTcpClientAsync(stop.Token);
        const ushort seed = 1;
        using var connection = new FiestaConnection(client.GetStream(), new FiestaRollingCipher(protocolTable, seed), NullCipher.Instance);
        ConnectionDiagnostics.Attach(connection,diagnostics,DiagnosticComponent.Login,9010,Guid.NewGuid());
        var transfers = new WorldTransferStore();
        var world = new LoginWorld(1, "FiestaLab", 6);
        try
        {
            var ok = await session.RunWorldSelectionAsync(connection, seed, admissionLoader.CreateProvider(), 1, world, 9110, transfers, stop.Token);
            diagnostics.Emit(DiagnosticSignal.LoginSelectionEnded,DiagnosticComponent.Login,new Dictionary<string,object?>{{"accepted",ok}});
            Console.WriteLine("Résultat sélection monde : " + ok);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            diagnostics.Emit(DiagnosticSignal.LoginSessionCancelled,DiagnosticComponent.Login);
            Console.Error.WriteLine("Session Login expirée ou annulée.");
        }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException)
        {
            diagnostics.Emit(DiagnosticSignal.SessionFailed,DiagnosticComponent.Login);
            Console.Error.WriteLine("Session Login interrompue : " + ex.GetType().Name);
        }
    }
    return 0;
}
catch (OperationCanceledException)
{
    return 0;
}
catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException)
{
    diagnostics.Emit(DiagnosticSignal.NetworkFailed,DiagnosticComponent.LoginHost);
    Console.Error.WriteLine("Erreur réseau : " + ex.GetType().Name);
    return 1;
}
finally { listener.Stop(); }
