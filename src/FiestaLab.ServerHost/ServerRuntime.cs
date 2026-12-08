using FiestaLab.Content;
using FiestaLab.Login;
using FiestaLab.WorldManager;

namespace FiestaLab.ServerHost;

/// <summary>Composition of the existing data, persistent roster, world and serial
/// session host. GameSessionHost retains ownership of its single WorldTransferStore.
/// Admission and transport providers remain explicit dependencies of GameSessionHost.
/// This class does not select a security implementation or expose a network listener.</summary>
public sealed class ServerRuntime
{
    public GameDataCatalog Data { get; }
    public CatalogCombatWorld World { get; }
    public AccountCharacterRoster Roster { get; }
    public GameSessionHost Sessions { get; }
    public GameSessionSettings Settings { get; }

    private ServerRuntime(GameDataCatalog data, CatalogCombatWorld world,
        AccountCharacterRoster roster, GameSessionSettings settings)
    {
        Data = data;
        World = world;
        Roster = roster;
        Settings = settings;
        Sessions = new GameSessionHost(roster, settings);
    }

    public static ServerRuntime Compose(GameDataCatalog data, ZoneDataIntegrity integrity,
        CatalogCombatWorld world, string persistenceDirectory, LoginWorld loginWorld,
        ushort worldPort, Func<int, ushort?> resolveZonePort,
        Func<InitialItemCell, byte[]?> resolveItemAttributes, int sightRadius)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(integrity);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(loginWorld);
        ArgumentNullException.ThrowIfNull(resolveZonePort);
        ArgumentNullException.ThrowIfNull(resolveItemAttributes);
        if (worldPort == 0 || sightRadius <= 0) throw new ArgumentOutOfRangeException(nameof(worldPort));

        var roster = new AccountCharacterRoster(persistenceDirectory, world,
            new JsonCombatCharacterStore(persistenceDirectory), data.Experience, classStats: data.ClassStats, combatSkills: data.CombatSkills);
        var fieldNames = data.Fields.Ordinary.ToDictionary(f => f.RuntimeId, f => f.ClientMap);
        string? MapName(int mapId) => fieldNames.GetValueOrDefault(mapId);
        int? MapId(string name) => data.Fields.ResolveOrdinary(name) is int id && world.IsRegistered(id)
            ? id : null;
        ushort? ZonePort(int id) => world.IsRegistered(id) ? resolveZonePort(id) : null;

        AvatarPresentation? Profile(OwnedCharacter character)
        {
            var appearance = character.Appearance;
            var kit = character.StarterKit;
            var snapshot = roster.SavedCharacter(character.AccountId, character.WorldNumber, character.Slot);
            if (appearance is null || kit is null || snapshot is null ||
                snapshot.CharacterId != character.CharacterId ||
                (data.Experience is null && snapshot.Experience != 0) ||
                data.Characters.Defaults.Find(appearance.Class) is not { Level: 1 } start ||
                MapName(snapshot.MapId) is not string map)
                return null;
            var band = roster.ResolveExperience(snapshot.Experience, snapshot.Level);
            var inventory = snapshot.Inventory ?? CharacterInventory.FromStarter(kit);
            var worn = inventory.Cells.Where(c => c.Box == 8).ToArray();
            if (worn.Length > 1 || worn.Any(c => c.Slot is not (10 or 12) || c.Lot != 1)) return null;
            var equipment = Enumerable.Repeat(ushort.MaxValue, 20).ToArray();
            foreach (var cell in worn) equipment[cell.Slot == 12 ? 2 : 4] = cell.ItemId;
            return new AvatarPresentation
            {
                Level = band is CharacterExperienceBand b ? b.Level : start.Level, LoginMap = map, Gender = appearance.Gender,
                Class = appearance.Class, Race = appearance.Race, Hair = appearance.Hair,
                HairColor = appearance.HairColor, Face = appearance.Face,
                Equipment = Array.AsReadOnly(equipment), LeftUpgrade = 0, RightUpgrade = 0,
                BodyUpgrade = 0, LegUpgrade = 0, ShoesUpgrade = 0,
                TutorialState = character.TutorialState ?? 0, TutorialStep = 0
            };
        }

        var settings = new GameSessionSettings(loginWorld, worldPort, Profile, data.Characters,
            data.CreationPolicy, roster.AllocateCharacterId, MapId, ZonePort, integrity, MapName,
            data.Skills, resolveItemAttributes, data.Npcs, data.Mobs, sightRadius);
        return new ServerRuntime(data, world, roster, settings);
    }
}
