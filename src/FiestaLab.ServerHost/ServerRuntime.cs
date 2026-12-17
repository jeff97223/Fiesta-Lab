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
    public CombatAutosave Autosave { get; }
    private readonly Func<CombatAutosave> mapAutosaveFactory;
    public CombatAutosave CreateMapAutosave(int mapId)=>World.InMap(mapId,mapAutosaveFactory);

    private ServerRuntime(GameDataCatalog data, CatalogCombatWorld world,
        AccountCharacterRoster roster, GameSessionSettings settings, CombatAutosave autosave, Func<CombatAutosave> mapAutosaveFactory)
    {
        Data = data;
        World = world;
        Roster = roster;
        Settings = settings;
        Autosave = autosave;
        this.mapAutosaveFactory=mapAutosaveFactory;
        Sessions = new GameSessionHost(roster, settings);
    }

    // Operational policy, not an inferred NA2016 gameplay constant.
    public static int ReadAutosaveIntervalTenths(string? seconds)
    {
        if (seconds is null) return 300;
        if (!int.TryParse(seconds, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int value) ||
            value <= 0 || value > int.MaxValue / 10)
            throw new ArgumentException("FIESTALAB_AUTOSAVE_SECONDS must be a positive whole number of seconds.");
        return value * 10;
    }

    public static ServerRuntime Compose(GameDataCatalog data, ZoneDataIntegrity integrity,
        CatalogCombatWorld world, string persistenceDirectory, LoginWorld loginWorld,
        ushort worldPort, Func<int, ushort?> resolveZonePort,
        Func<InitialItemCell, byte[]?> resolveItemAttributes, int sightRadius, int autosaveIntervalTenths = 300)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(integrity);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(loginWorld);
        ArgumentNullException.ThrowIfNull(resolveZonePort);
        ArgumentNullException.ThrowIfNull(resolveItemAttributes);
        if (worldPort == 0 || sightRadius <= 0) throw new ArgumentOutOfRangeException(nameof(worldPort));

        if (autosaveIntervalTenths <= 0) throw new ArgumentOutOfRangeException(nameof(autosaveIntervalTenths));
        if(data.AbnormalStates is {} states && data.AbnormalStatePolicies is {} policies)
            world.ConfigureTbCurses(states,policies);
        world.ConfigureClassicRiding(data.MountMovement,data.InventoryItems,data.CombatSkills?.RideUseTiming,
            id=>data.Fields.Ordinary.Any(f=>f.RuntimeId==id&&f.CanRide!=0));
        var store = new JsonCombatCharacterStore(persistenceDirectory);
        var roster = new AccountCharacterRoster(persistenceDirectory, world,
            store, data.Experience, classStats: data.ClassStats, combatSkills: data.CombatSkills,
            parameterItems: data.InventoryItems, freeStatCatalog: data.FreeStats, passiveSkills: data.Skills);
        // Current serial host: one character write per advance, using the same store.
        var autosave = new CombatAutosave(world, store, autosaveIntervalTenths, maxCharactersPerAdvance: 1);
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
                MapName(snapshot.MapId) is not string map)
                return null;
            var band = roster.ResolveExperience(snapshot.Experience, snapshot.Level);
            // Existing owned characters can have a promoted class that is not
            // offered by the creation table. Require its real saved level and
            // native class row; the creation policy is unchanged.
            var start = data.Characters.Defaults.Find(appearance.Class);
            ushort level;
            if(start is {Level:1})level=band?.Level??start.Level;
            else if(band is {} promoted&&snapshot.Level==promoted.Level&&
                data.ClassStats?.Find(appearance.Class,promoted.Level) is not null)level=promoted.Level;
            else return null;
            var inventory = snapshot.Inventory ?? CharacterInventory.FromStarter(kit);
            var worn = inventory.Cells.Where(c => c.Box == 8).ToArray();
            if (worn.Count(c=>PlainEquipmentLayout.IsWeapon(c,data.InventoryItems))>1 ||
                worn.Any(c=>!PlainEquipmentLayout.IsSlot(c.Slot)||c.Lot!=1)) return null;
            var equipment = Enumerable.Repeat(ushort.MaxValue, 20).ToArray();
            foreach (var cell in worn.Where(c=>PlainEquipmentLayout.AvatarIndex(c.Slot)>=0))
                equipment[PlainEquipmentLayout.AvatarIndex(cell.Slot)]=cell.ItemId;
            return new AvatarPresentation
            {
                Level = level, LoginMap = map, Gender = appearance.Gender,
                Class = appearance.Class, Race = appearance.Race, Hair = appearance.Hair,
                HairColor = appearance.HairColor, Face = appearance.Face,
                Equipment = Array.AsReadOnly(equipment), LeftUpgrade = 0, RightUpgrade = 0,
                BodyUpgrade = 0, LegUpgrade = 0, ShoesUpgrade = 0,
                TutorialState = character.TutorialState ?? 0, TutorialStep = 0
            };
        }

        var settings = new GameSessionSettings(loginWorld, worldPort, Profile, data.Characters,
            data.CreationPolicy, roster.AllocateCharacterId, MapId, ZonePort, integrity, MapName,
            data.Skills, resolveItemAttributes, data.Npcs, data.Mobs, sightRadius) { ActionViews=data.ActionViews };
        return new ServerRuntime(data, world, roster, settings, autosave,
            ()=>new CombatAutosave(world,store,autosaveIntervalTenths,maxCharactersPerAdvance:1));
    }
}
