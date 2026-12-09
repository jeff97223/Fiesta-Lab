using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.EmuZone;
using FiestaLab.Login;
using FiestaLab.WorldManager;

namespace FiestaLab.ServerHost;

/// <summary>First-map preparation against the reviewed RouN data. This preparation
/// is intentionally an offline P1 scenario; it does not supply external admission
/// or choose combat conversions for maps with monsters.</summary>
public sealed record RouNPreparation(ServerRuntime Runtime, int MapId,
    EmuZoneBlockNavigation Navigation, MobRegenPlan Population)
{
    public static async Task<RouNPreparation> LoadAsync(string directory,
        string persistenceDirectory, ushort worldPort, ushort zonePort)
    {
        if (worldPort == 0 || zonePort == 0 || worldPort == zonePort)
            throw new ArgumentException("Distinct nonzero service ports required");
        string root = Path.GetFullPath(directory);
        var data = await GameDataCatalog.LoadAsync(root);
        var integrity = ZoneDataIntegrity.Load(root);
        int map = data.Fields.ResolveOrdinary("RouN") ??
            throw new InvalidDataException("No ordinary RouN field");
        var source = new FieldPopulationSource(Path.Combine(root, "MobRegen"),
            data.Fields, data.Mobs, data.Weapons);
        var population = source.LoadPlan(map);
        // The pinned original RouN file has no active regeneration rows.
        // Never silently omit monsters if another data revision adds them.
        if (population.DeclaredPopulation != 0 || population.Exclusions.Count != 0)
            throw new InvalidDataException("RouN population needs an explicit combat configuration");
        var nav = EmuZoneBlockNavigation.Load(map, Path.Combine(root, "BlockInfo", "RouN.shbd"));
        var world = new CatalogCombatWorld(id =>
        {
            if (id != map) throw new InvalidOperationException("Unregistered starter field");
            var instance = new CatalogCombatMap(id, 64, data.Mobs, data.Weapons, nav,
                (m, from, to) => nav.CanTraverse(m, from, to),
                _ => null, _ => throw new InvalidOperationException("No combat in this empty-map preparation"),
                _ => throw new InvalidOperationException("No combat in this empty-map preparation"),
                (_, _) => throw new InvalidOperationException("No combat in this empty-map preparation"),
                500, playerStepBudget: _ => 12);
            instance.Populate(population);
            return instance;
        });
        world.Register(map);
        var runtime = ServerRuntime.Compose(data, integrity, world, persistenceDirectory,
            new LoginWorld(1, "FiestaLab", 6), worldPort,
            id => id == map ? zonePort : null, cell => data.InventoryItems is { } items
                ? Na2016PlainStarterAttributes.Resolve(items, cell)
                : Na2016PlainStarterAttributes.Resolve(data.Characters, cell), 10000);
        return new(runtime, map, nav, population);
    }
}
