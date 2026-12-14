using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.Login;
using FiestaLab.ServerHost;
using FiestaLab.WorldManager;
using FiestaLibReloaded.Networking;

if (args.Length == 1 && args[0] == "--check-protocol")
{
    byte[] verified = Na2016ProtocolTable.LoadVerified();
    Console.WriteLine($"NA2016 protocol table verified: {verified.Length} bytes, SHA-256 {Na2016ProtocolTable.ExpectedSha256}");
    return 0;
}

if (args.Length == 2 && args[0] == "--play")
{
    return await RunPlayableServerAsync(args[1]);
}

if (args.Length != 2 || args[0] is not ("--check-roun" or "--check-world" or "--check-play-data"))
{
    Console.WriteLine("Fiesta Lab ServerHost");
    Console.WriteLine("Mode diagnostic : FiestaLab.ServerHost --check-roun <dossier 9Data/Shine>");
    Console.WriteLine("Diagnostic deux cartes : FiestaLab.ServerHost --check-world <dossier 9Data/Shine>");
    Console.WriteLine("Diagnostic donnees du mode jeu : FiestaLab.ServerHost --check-play-data <dossier 9Data/Shine>");
    Console.WriteLine("Mode serveur    : FiestaLab.ServerHost --play <dossier 9Data/Shine>");
    return 2;
}

var temporary = Directory.CreateTempSubdirectory("fiestalab-server-check-");
try
{
    bool playData = args[0] == "--check-play-data";
    bool twoMaps = args[0] == "--check-world" || playData;
    var preparation = await RouNPreparation.LoadAsync(args[1], temporary.FullName, 9110, 9011,
        includeForest: twoMaps,includeAdjacent:playData);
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
    if (twoMaps)
    {
        int adjacent = preparation.ForestMapId ?? throw new InvalidDataException("Missing adjacent map");
        var portals = preparation.Portals ?? throw new InvalidDataException("Missing portal settings");
        var fields = runtime.Data.Fields;
        var gate = runtime.Data.Npcs.Gates.Single(g => g.Npc.Map=="RouN" && g.Npc.Argument=="GateRou2");
        var backGate = runtime.Data.Npcs.Gates.Single(g => g.Npc.Map=="RouCos01" && g.Npc.Argument=="GateRouCos011");
        if (fields.ResolveOrdinary(gate.Link.ServerMap)!=adjacent ||
            fields.ResolveOrdinary(backGate.Link.ServerMap)!=preparation.MapId)
            throw new InvalidDataException("Unexpected original portal destination");
        foreach (int mapId in new[]{preparation.MapId,adjacent})
        {
            var point=portals.RevivePoint?.Invoke(mapId) ??
                throw new InvalidDataException("Missing ordinary revive point for map "+mapId);
            string mapName=runtime.Settings.ResolveMapName(point.MapId) ??
                throw new InvalidDataException("Missing revive destination name");
            var geometry=FiestaLab.EmuZone.EmuZoneBlockNavigation.Load(point.MapId,
                Path.Combine(Path.GetFullPath(args[1]),"BlockInfo",mapName+".shbd"));
            if(!geometry.CanTraverse(point.MapId,point.Position,point.Position))
                throw new InvalidDataException("Blocked configured revive point: "+mapName);
            Console.WriteLine($"Revive from {runtime.Settings.ResolveMapName(mapId)}: {mapName} ({point.Position.X},{point.Position.Y})");
        }
        // Separate temporary fixture at the original gate; this check does not
        // claim to have walked from the true starting location.
        int gateId=runtime.Roster.AllocateCharacterId();
        string gateName=Enumerable.Range(1,100).Select(i=>"LabGate"+i).First(policy.AllowsName);
        if(runtime.Roster.Create(2,1,0,gateId,gateName,preparation.MapId,gate.Npc.Position,start.Hp,appearance,kit,0)!=Outcome.Ok ||
            runtime.Roster.Connect(2,1,0,2,out var gateRoute)!=Outcome.Ok || gateRoute is null)
            throw new InvalidDataException("Offline gate fixture failed");
        runtime.World.Tick(0);
        var prompt=runtime.Roster.BeginOwnedPortal(2,1,gateRoute.Value,gate.Npc.RowId,portals.Access);
        if(prompt.Outcome!=Outcome.Ok || prompt.Prompt is null ||
            runtime.Roster.ConfirmOwnedPortal(2,1,gateRoute.Value,prompt.Prompt.Value.Id,true,portals.Access,out var arrived)!=Outcome.Ok ||
            arrived is null || arrived.Value.MapId!=adjacent ||
            runtime.World.Capture(arrived.Value).Position!=gate.Link.Arrival ||
            !preparation.PlacementReports.TryGetValue(adjacent,out var report))
            throw new InvalidDataException("Offline portal or population check failed");
        Console.WriteLine($"Adjacent map: {report.Spawned} supported monsters placed; {report.Failures.Count} unplaced");
        foreach(var failure in report.Failures)
            Console.WriteLine($"Unplaced: {failure.Id} {failure.GroupIndex} {failure.MobName}");
        if(runtime.Roster.Disconnect(2,1,arrived.Value)!=Outcome.Ok ||
            runtime.Roster.Connect(2,1,0,3,out var restored)!=Outcome.Ok || restored is null ||
            restored.Value.MapId!=adjacent || runtime.Roster.Disconnect(2,1,restored.Value)!=Outcome.Ok)
            throw new InvalidDataException("Offline adjacent map persistence check failed");
        Console.WriteLine("Two-map offline portal, regeneration positions and reconnect verified.");
        if(report.Failures.Count!=0)
            Console.WriteLine("WARNING: some supported spawn placements failed; review the reported entries.");
    }
    if(playData)
    {
        Console.WriteLine("Prepared maps: "+string.Join(", ",preparation.PreparedMaps));
        var settings=preparation.Portals ?? throw new InvalidDataException("Missing play portal settings");
        var names=preparation.PreparedMaps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var links=runtime.Data.Npcs.Gates.Where(g=>names.Contains(g.Npc.Map) &&
            names.Contains(g.Link.ServerMap)).ToArray();
        int tested=0;
        foreach(var link in links)
        {
            int from=runtime.Settings.ResolveMapId(link.Npc.Map) ??
                throw new InvalidDataException("Unregistered source "+link.Npc.Map);
            int to=runtime.Settings.ResolveMapId(link.Link.ServerMap) ??
                throw new InvalidDataException("Unregistered destination "+link.Link.ServerMap);
            long account=100+tested;
            int characterId=runtime.Roster.AllocateCharacterId();
            string testName="LabLink"+account;
            if(!policy.AllowsName(testName) ||
                runtime.Roster.Create(account,1,0,characterId,testName,from,link.Npc.Position,start.Hp,appearance,kit,0)!=Outcome.Ok ||
                runtime.Roster.Connect(account,1,0,4,out var departure)!=Outcome.Ok || departure is null)
                throw new InvalidDataException("Offline gate fixture failed: "+link.Npc.Argument);
            var prompt=runtime.Roster.BeginOwnedPortal(account,1,departure.Value,link.Npc.RowId,settings.Access);
            if(prompt.Outcome!=Outcome.Ok || prompt.Prompt is not { } ticket ||
                runtime.Roster.ConfirmOwnedPortal(account,1,departure.Value,ticket.Id,true,settings.Access,out var destination)!=Outcome.Ok ||
                destination is null || destination.Value.MapId!=to ||
                runtime.World.Capture(destination.Value).Position!=link.Link.Arrival ||
                runtime.Roster.Disconnect(account,1,destination.Value)!=Outcome.Ok ||
                runtime.Roster.Connect(account,1,0,5,out var restored)!=Outcome.Ok || restored is null ||
                restored.Value.MapId!=to || runtime.World.Capture(restored.Value).Position!=link.Link.Arrival ||
                runtime.Roster.Disconnect(account,1,restored.Value)!=Outcome.Ok)
                throw new InvalidDataException("Offline link or persistence check failed: "+link.Npc.Argument);
            tested++;
            Console.WriteLine($"PASS gate {link.Npc.Argument}: {link.Npc.Map} -> {link.Link.ServerMap}");
        }
        if(runtime.World.PlayerCount!=0 || preparation.PreparedMaps.Any(n=>
            runtime.Settings.ResolveMapId(n) is not int map || !preparation.PlacementReports.ContainsKey(map)))
            throw new InvalidDataException("Incomplete play map coverage or active route leak");
        Console.WriteLine($"PASS play data: {preparation.PreparedMaps.Count} maps, {tested} directed gates, offline reconnect.");
        Console.WriteLine("Population exclusions and unplaced slots above are limitations, not full gameplay coverage.");
    }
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

static async Task<int> RunPlayableServerAsync(string shineDirectory)
{
    byte[] protocolTable;
    try
    {
        protocolTable = Na2016ProtocolTable.LoadVerified();
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidDataException)
    {
        Console.Error.WriteLine("Table protocole refusee : " + ex.Message);
        return 2;
    }

    string saveDir = Path.Combine(AppContext.BaseDirectory, "save");
    Directory.CreateDirectory(saveDir);

    Console.WriteLine("Chargement des donnees de Roumen et des cartes voisines...");
    int autosaveInterval;
    try
    {
        autosaveInterval = ServerRuntime.ReadAutosaveIntervalTenths(
            Environment.GetEnvironmentVariable("FIESTALAB_AUTOSAVE_SECONDS"));
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine("Configuration autosave invalide : " + ex.Message);
        return 2;
    }
    var preparation = await RouNPreparation.LoadAsync(shineDirectory, saveDir, 9110, 9011,
        includeForest: true, autosaveIntervalTenths: autosaveInterval, includeAdjacent: true);
    var runtime = preparation.Runtime;

    // Local laboratory fixture only: the 32 ASCII characters are the test secret.
    var password = Encoding.ASCII.GetBytes("098f6bcd4621d373cade4e832627b4f6");
    LocalTestAccount account;
    try { account = new LocalTestAccount("test", password); }
    finally { CryptographicOperations.ZeroMemory(password); }

    var admissionLoader = new ExternalAdmissionLoader();
    if (!admissionLoader.IsConfigured) Console.WriteLine("Admission Login refusee par defaut : aucun plugin valide configure.");
    var zoneAdmissionLoader = new ExternalZoneAdmissionLoader();
    if (!zoneAdmissionLoader.IsConfigured) Console.WriteLine(ExternalZoneAdmissionLoader.ClosedMessage);

    Action<string>? loginDiagnostic = Environment.GetEnvironmentVariable("FIESTALAB_LOGIN_DIAGNOSTICS") == "1"
        ? Console.Error.WriteLine : null;
    var login = new LoginSession(new LoginVersionGate("10022024000000"), new LoginAccountGate(account), loginDiagnostic);
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

    Console.WriteLine("Demarrage Fiesta Lab ServerHost en local (127.0.0.1) :");
    Console.WriteLine("  - Login        : port 9010 (compte de laboratoire: test)");
    Console.WriteLine("  - WorldManager : port 9110");
    Console.WriteLine($"  - Zone ({string.Join(" / ",preparation.PreparedMaps)}) : port 9011");
    Console.WriteLine($"  - Autosave     : {autosaveInterval / 10} s de gameplay actif");
    Console.WriteLine("Appuyez sur Ctrl+C pour arreter le serveur.");

    const ushort seed = 1;
    var clock = new SerialSimulationClock();
    try
    {
        await SerialHostLoop.RunAsync(
            () => new LocalGameListeners(9010, 9110, 9011),
            async (listeners, serverToken) =>
            {
                var sessionResult = await runtime.Sessions.RunLocalAsync(
                    listeners,
                    login,
                    seed,
                    admissionLoader.CreateProvider(),
                    1,
                    socket => new FiestaConnection(socket.GetStream(), new FiestaRollingCipher(protocolTable, seed), NullCipher.Instance),
                    socket => new FiestaConnection(socket.GetStream(), new FiestaRollingCipher(protocolTable, seed), NullCipher.Instance),
                    // Independent operator-supplied authentication; missing or failed providers deny.
                    (socket, entry, token) => zoneAdmissionLoader.AdmitAsync(socket, entry, token, Console.Error.WriteLine),
                    async (w, z, session, _, token) =>
                    {
                        IReadOnlyList<MapCombatTick> frame = Array.Empty<MapCombatTick>();
                        clock.Resume();
                        try
                        {
                            var gameplay = await ZoneGameplayTransport.RunAsync(w, z, session, 10000, 500,
                                () => clock.NowTenths, now => { frame = runtime.World.Tick(now); }, token,
                                portalSettings: preparation.Portals, inventorySettings: new ZoneInventorySettings(runtime.Settings.Attributes, runtime.Data.InventoryItems),
                                combatFrames: () => frame, previousWorldTick: runtime.World.LastTickTenths,
                                afterWorldTick: () =>
                                {
                                    var saved = runtime.Autosave.Advance();
                                    foreach (var failure in saved.Failures)
                                        Console.Error.WriteLine($"Autosave echouee : personnage {failure.CharacterId}, {failure.ErrorType}");
                                }, packetDiagnostic: loginDiagnostic,
                                // This local host only admits its configured test account (ID 1).
                                // Explicit opt-in; disabled for every other host and account.
                                laboratoryAccountId: Environment.GetEnvironmentVariable("FIESTALAB_LAB_COMMANDS") == "1"
                                    ? 1L : null);
                            // Report the exact gameplay stop reason; no packet bodies, login
                            // credentials or security data are written to the console.
                            Console.WriteLine("Fin gameplay : " + gameplay.End +
                                (gameplay.Opcode is ushort op ? $" (opcode 0x{op:X4})" : ""));
                        }
                        finally { clock.Pause(); }
                    },
                    serverToken, loginDiagnostic);
                Console.WriteLine("Session terminee : " + sessionResult);
            },
            ex => Console.Error.WriteLine(ex is OperationCanceledException
                ? "Session expiree ou annulee localement ; serveur maintenu."
                : "Session interrompue : " + ex.Message),
            stop.Token);
    }
    catch (SocketException ex)
    {
        Console.Error.WriteLine("Impossible d'ouvrir les ports serveur : " + ex.SocketErrorCode);
        return 1;
    }

    return 0;
}
