using FiestaLab.Content;

if (args.Length != 1 && !(args.Length == 2 && args[1] == "--check-items"))
{
    Console.WriteLine("Usage: FiestaLab.DataCheck <reviewed 9Data/Shine directory>");
    Console.WriteLine("Read-only data preparation. This tool is not a game server.");
    return 2;
}

try
{
    var data = await GameDataCatalog.LoadAsync(args[0]);
    if (args.Length == 2)
    {
        var items = await InventoryItemCatalog.LoadAsync(args[0]);
        Console.WriteLine($"Unique item definitions: {items.Count}");
        Console.WriteLine($"Ambiguous item IDs: {items.AmbiguousIds.Count}");
        Console.WriteLine($"Class definitions: {items.ClassCount}, use-class rows: {items.UseClassCount}");
        foreach (var starter in data.Starters)
        {
            var kit = data.Characters.Find(starter.Class);
            if (kit is null) throw new InvalidDataException("Missing starter kit");
            if (kit.Items.Any(i => items.Find(i.ItemId) is null) ||
                !items.CanEquip(kit.WeaponId, kit.Class, 1) ||
                items.Find(kit.WeaponId)?.EquipCode != kit.WeaponSlot)
                throw new InvalidDataException($"Item catalogue mismatch for starter class {kit.Class}");
            Console.WriteLine($"Starter class {kit.Class}: item IDs and weapon eligibility verified");
        }
    }
    if (args.Length == 2)
    {
        var itemCatalog = await InventoryItemCatalog.LoadAsync(args[0]);
        var drops = await MonsterDropCatalog.LoadAsync(args[0],itemCatalog);
        Console.WriteLine($"Drop groups: {drops.GroupCount}, group rows: {drops.GroupRowCount}, mob rows: {drops.MobRowCount}");
        Console.WriteLine($"Item membership groups: {drops.MembershipGroupCount}");
        Console.WriteLine($"Item index mismatches: {string.Join(",",drops.NameMismatchIds)}");
        Console.WriteLine($"Unresolved drop groups: {drops.UnresolvedGroups.Count}; unresolved item references: {drops.UnresolvedItemReferences.Count}");
        var slime = drops.Candidates("Slime","RouCos01");
        var potions = slime.Where(x => x.Rule.Group == "Potion01").Select(x => x.Item.Id).Distinct().Order().ToArray();
        var arms = slime.Where(x => x.Rule.Group == "NamedWeapon2").Select(x => x.Item.Id).Distinct().Order().ToArray();
        Console.WriteLine($"Slime: Potion01 IDs {string.Join(",",potions)}, NamedWeapon2 candidates {arms.Length}");
        if (!potions.SequenceEqual(new ushort[]{3500,3505}) || arms.Length != 35 ||
            !slime.Any(x => MonsterDropCatalog.PlainReward(x,1).HasValue))
            throw new InvalidDataException("Unexpected Slime drop candidate join");
    }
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
