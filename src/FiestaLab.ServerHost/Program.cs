using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.Login;
using FiestaLab.ServerHost;
using FiestaLab.WorldManager;
using FiestaLibReloaded.Networking;

if (args.Length == 3 && args[0] == "--play")
{
    return await RunPlayableServerAsync(args[1], args[2]);
}

if (args.Length != 2 || args[0] != "--check-roun")
{
    Console.WriteLine("Fiesta Lab ServerHost");
    Console.WriteLine("Mode diagnostic : FiestaLab.ServerHost --check-roun <dossier 9Data/Shine>");
    Console.WriteLine("Mode serveur    : FiestaLab.ServerHost --play <dossier 9Data/Shine> <Shine-engine-archive.zip>");
    return 2;
}

var temporary = Directory.CreateTempSubdirectory("fiestalab-server-check-");
try
{
    var preparation = await RouNPreparation.LoadAsync(args[1], temporary.FullName, 9110, 9011);
    var runtime = preparation.Runtime;
    var start = runtime.Data.Characters.Defaults.Find(1) ??
        throw new InvalidDataException("Missing warrior start");
    var kit = runtime.Data.Characters.Find(1) ??
        throw new InvalidDataException("Missing warrior kit");
    var policy = runtime.Data.CreationPolicy;
    var appearance = new CharacterAppearance(0, 1, 1, policy.FreeHair[0],
        policy.FreeColors[0], policy.FreeFaces[0]);
    string name = Enumerable.Range(1, 100).Select(i => "LabHero" + i).First(policy.AllowsName);
    int id = runtime.Roster.AllocateCharacterId();
    if (!policy.AllowsAppearance(appearance) || !start.Map.Equals("RouN", StringComparison.OrdinalIgnoreCase) ||
        runtime.Roster.Create(1, 1, 0, id, name, preparation.MapId,
            new PursuitPoint(start.X, start.Y), start.Hp, appearance, kit, 0) != Outcome.Ok)
        throw new InvalidDataException("Offline creation failed");
    var character = runtime.Roster.List(1, 1).Single();
    var profile = runtime.Settings.ResolveProfile(character);
    if (profile is null || profile.LoginMap != start.Map ||
        runtime.Settings.ResolveMapId(start.Map) != preparation.MapId)
        throw new InvalidDataException("Character profile or field binding failed");
    if (runtime.Roster.Connect(1, 1, 0, 1, out var route) != Outcome.Ok || route is null)
        throw new InvalidDataException("Offline RouN entry failed");
    var state = runtime.World.Capture(route.Value);
    if (state.Position != new PursuitPoint(start.X, start.Y) ||
        runtime.Roster.Disconnect(1, 1, route.Value) != Outcome.Ok || runtime.World.PlayerCount != 0)
        throw new InvalidDataException("Offline position or save failed");
    var reloaded = new AccountCharacterRoster(temporary.FullName, runtime.World,
        new JsonCombatCharacterStore(temporary.FullName));
    if (reloaded.SavedCharacter(1, 1, 0) is not { } saved ||
        saved.CharacterId != id || saved.MapId != preparation.MapId ||
        saved.X != start.X || saved.Y != start.Y)
        throw new InvalidDataException("Offline persistence verification failed");
    Console.WriteLine("Runtime composed: Login / WorldManager / Zone");
    Console.WriteLine($"RouN field: {preparation.MapId}; movement bitmap: {preparation.Navigation.WidthTiles}x{preparation.Navigation.HeightTiles}");
    Console.WriteLine($"RouN original declared monsters: {preparation.Population.DeclaredPopulation}");
    Console.WriteLine($"Offline creation, field entry and reload verified at {saved.X},{saved.Y}");
    Console.WriteLine("Live NA2016 authentication and network admission were not tested.");
    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
    ArgumentException or FormatException or InvalidOperationException or OverflowException or KeyNotFoundException)
{
    Console.Error.WriteLine("Server preparation failed: " + ex.Message);
    return 1;
}
finally { temporary.Delete(recursive: true); }

static async Task<int> RunPlayableServerAsync(string shineDirectory, string archivePath)
{
    byte[] protocolTable;
    try
    {
        protocolTable = ReadProtocolTable(archivePath);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidDataException)
    {
        Console.Error.WriteLine("Table protocole refusee : " + ex.Message);
        return 2;
    }

    string saveDir = Path.Combine(AppContext.BaseDirectory, "save");
    Directory.CreateDirectory(saveDir);

    Console.WriteLine("Chargement des donnees RouN et RouCos01...");
    var preparation = await RouNPreparation.LoadAsync(shineDirectory, saveDir, 9110, 9011, includeForest: true);
    var runtime = preparation.Runtime;

    var password = Encoding.ASCII.GetBytes("test");
    LocalTestAccount account;
    try { account = new LocalTestAccount("test", password); }
    finally { CryptographicOperations.ZeroMemory(password); }

    var login = new LoginSession(new LoginVersionGate("10022024000000"), new LoginAccountGate(account));
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

    Console.WriteLine("Demarrage Fiesta Lab ServerHost en local (127.0.0.1) :");
    Console.WriteLine("  - Login        : port 9010 (compte: test / test)");
    Console.WriteLine("  - WorldManager : port 9110");
    Console.WriteLine("  - Zone (RouN / RouCos01) : port 9011");
    Console.WriteLine("Appuyez sur Ctrl+C pour arreter le serveur.");

    const ushort seed = 1;
    int tick = 0; // world lifetime, not connection lifetime
    while (!stop.Token.IsCancellationRequested)
    {
        try
        {
            using var listeners = new LocalGameListeners(9010, 9110, 9011);
            var sessionResult = await runtime.Sessions.RunLocalAsync(
                listeners,
                login,
                seed,
                new PinataPassthroughSecuritySession(),
                1,
                socket => new FiestaConnection(socket.GetStream(), new FiestaRollingCipher(protocolTable, seed), NullCipher.Instance),
                socket => new FiestaConnection(socket.GetStream(), new FiestaRollingCipher(protocolTable, seed), NullCipher.Instance),
                (socket, _, _) => ValueTask.FromResult<FiestaConnection?>(
                    new FiestaConnection(socket.GetStream(), new FiestaRollingCipher(protocolTable, seed), NullCipher.Instance)),
                async (w, z, session, _, token) =>
                {
                    IReadOnlyList<MapCombatTick> frame = Array.Empty<MapCombatTick>();
                    await ZoneGameplayTransport.RunAsync(w, z, session, 10000, 500,
                        () => tick++, now => { frame = runtime.World.Tick(now); }, token,
                        portalSettings: preparation.Portals, inventorySettings: new ZoneInventorySettings(runtime.Settings.Attributes, runtime.Data.InventoryItems),
                        combatFrames: () => frame);
                },
                stop.Token);
            Console.WriteLine("Session terminee : " + sessionResult);
        }
        catch (OperationCanceledException)
        {
            break;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Session interrompue : " + ex.Message);
        }
    }

    return 0;
}

static byte[] ReadProtocolTable(string archivePath)
{
    const string entryName = "github" + ".com/shine-o/shine.engine.emulator@v0.0.0-20211101191415-525a05cc333f/configs/login.yml";
    const string tableSha256 = "619CA7372ECEA39F2F168A2CC516FC89A71F7DC95F0CCE87FFE908EC842D76DF";
    if (new FileInfo(archivePath).Length > 8 * 1024 * 1024)
        throw new InvalidDataException("Archive exceeds diagnostic limit.");
    using var zip = ZipFile.OpenRead(archivePath);
    var entries = zip.Entries.Where(e => e.FullName == entryName).ToArray();
    if (entries.Length != 1 || entries[0].Length > 65536)
        throw new InvalidDataException("Missing or invalid protocol configuration.");
    using var stream = entries[0].Open();
    using var reader = new StreamReader(stream);
    var buffer = new char[65537];
    int count = reader.ReadBlock(buffer, 0, buffer.Length);
    if (count == buffer.Length)
        throw new InvalidDataException("Configuration exceeds limit.");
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
