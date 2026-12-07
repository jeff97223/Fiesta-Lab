using FiestaLab.Content;

if (args.Length != 1)
{
    Console.WriteLine("Usage: FiestaLab.DataCheck <reviewed 9Data/Shine directory>");
    Console.WriteLine("Read-only data preparation. This tool is not a game server.");
    return 2;
}

try
{
    var data = await GameDataCatalog.LoadAsync(args[0]);
    Console.WriteLine($"Character definitions: {data.Characters.Defaults.Starts.Count}");
    Console.WriteLine($"Mob definitions: {data.Mobs.Count}");
    Console.WriteLine($"Mob attack definitions: {data.Weapons.AttackCount}");
    Console.WriteLine($"MapInfo definitions: {data.Npcs.Maps.Count}");
    Console.WriteLine($"NPC placements: {data.Npcs.Npcs.Count}");
    Console.WriteLine($"Resolved gates: {data.Npcs.Gates.Count}");
    Console.WriteLine($"Excluded gates: {data.Npcs.Exclusions.Count}");
    Console.WriteLine($"Field definitions: {data.Fields.Fields.Count}");
    Console.WriteLine($"Ordinary fields: {data.Fields.Ordinary.Count}");
    Console.WriteLine($"Ambiguous skill IDs: {data.Skills.AmbiguousIds.Count}");
    foreach (var starter in data.Starters)
    {
        Console.WriteLine($"Class {starter.Class}: {starter.Map}, runtime field {starter.RuntimeMapId?.ToString() ?? "unresolved"}");
        Console.WriteLine(starter.Ready ? "  Starter data ready" : "  " + string.Join("; ", starter.Issues));
    }
    int ready = data.Starters.Count(s => s.Ready);
    Console.WriteLine($"Starter data: {ready}/{data.Starters.Count} ready");
    // All catalogue reads succeeded. A nonzero exit indicates unresolved starter data.
    return data.Starters.Count > 0 && ready == data.Starters.Count ? 0 : 1;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
    FormatException or InvalidOperationException or OverflowException or KeyNotFoundException)
{
    Console.Error.WriteLine("Data preparation failed: " + ex.Message);
    return 1;
}
