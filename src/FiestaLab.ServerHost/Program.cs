
// Le code complet de l'implémentation du serveur (disponible dans le dépôt source) gère les modes '--play' et '--check-roun' avec la configuration réseau et la persistance des données.
/*
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.ServerHost;

if (args.Length != 2 || args[0] != "--check-roun")
{
    Console.WriteLine("Fiesta Lab ServerHost — assembled runtime preparation");
    Console.WriteLine("Usage: FiestaLab.ServerHost --check-roun <reviewed 9Data/Shine directory>");
    Console.WriteLine("Live client admission requires the external providers. No network service is started by this executable.");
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
*/
