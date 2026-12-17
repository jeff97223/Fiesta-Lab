namespace FiestaLab.Content;

/// <summary>One read-only server-data snapshot assembled from the existing catalogue readers.
/// It neither starts network services nor performs client authentication.</summary>
public sealed class GameDataCatalog
{
    public CharacterStarterCatalog Characters { get; }
    public CharacterCreationPolicy CreationPolicy { get; }
    public StarterSkillCatalog Skills { get; }
    public CharacterExperienceCatalog? Experience { get; }
    public CharacterMovementSpeed? MovementSpeed { get; }
    public MountMovementCatalog? MountMovement { get; }
    public CharacterFreeStatCatalog? FreeStats { get; }
    public CharacterClassCatalog? ClassStats { get; }
    public CombatSkillCatalog? CombatSkills { get; }
    public InventoryItemCatalog? InventoryItems { get; }
    public AbnormalStateCatalog? AbnormalStates { get; }
    public AbnormalStateSavePolicies? AbnormalStatePolicies { get; }
    public MobCatalog Mobs { get; }
    public MobWeaponCatalog Weapons { get; }
    public NpcPortalCatalog Npcs { get; }
    public FieldCatalog Fields { get; }
    public ActionViewCatalog? ActionViews { get; private init; }
    public IReadOnlyList<StarterDataStatus> Starters { get; }

    private GameDataCatalog(CharacterStarterCatalog characters, CharacterCreationPolicy policy,
        StarterSkillCatalog skills, MobCatalog mobs, MobWeaponCatalog weapons,
        NpcPortalCatalog npcs, FieldCatalog fields, CharacterExperienceCatalog? experience,
        CharacterClassCatalog? classStats, CombatSkillCatalog? combatSkills, InventoryItemCatalog? inventoryItems, CharacterFreeStatCatalog? freeStats,
        AbnormalStateCatalog? abnormalStates,AbnormalStateSavePolicies? abnormalStatePolicies,CharacterMovementSpeed? movementSpeed,MountMovementCatalog? mountMovement)
    {
        Characters = characters;
        CreationPolicy = policy;
        Skills = skills;
        Mobs = mobs;
        Weapons = weapons;
        Npcs = npcs;
        Fields = fields;
        Experience = experience;
        MovementSpeed = movementSpeed;
        MountMovement=mountMovement;
        FreeStats = freeStats;
        ClassStats = classStats;
        CombatSkills = combatSkills;
        InventoryItems = inventoryItems;
        AbnormalStates = abnormalStates;
        AbnormalStatePolicies = abnormalStatePolicies;

        // Report missing links rather than replacing original data with guessed values.
        var statuses = new List<StarterDataStatus>();
        foreach (var start in Characters.Defaults.Starts.Where(s => s.Level == 1 && s.Experience == 0)
                     .OrderBy(s => s.Class))
        {
            var issues = new List<string>();
            int? mapId = Fields.ResolveOrdinary(start.Map);
            if (mapId is null) issues.Add("Starting map has no unique ordinary field");
            var kit = Characters.Find(start.Class);
            if (kit is null) issues.Add("Missing starter kit");
            else
            {
                try { _ = Skills.Classify(kit); }
                catch (InvalidDataException ex) { issues.Add(ex.Message); }
            }
            statuses.Add(new(start.Class, start.Map, mapId, issues.AsReadOnly()));
        }
        Starters = statuses.AsReadOnly();
    }

    /// <summary>Load reviewed server files from the original 9Data/Shine directory.
    /// No source files or persistent characters are modified.</summary>
    public static async Task<GameDataCatalog> LoadAsync(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        string root = Path.GetFullPath(directory);
        string At(string name) => Path.Combine(root, name);
        string defaultsPath = At("DefaultCharacterData.txt");
        if (new FileInfo(defaultsPath).Length > 1024 * 1024)
            throw new InvalidDataException("Character defaults too large");
        var defaults = CharacterCreationCatalog.Parse(await File.ReadAllTextAsync(defaultsPath));
        var characters = await CharacterStarterCatalog.LoadAsync(defaults, At("ItemInfo.shn"));
        var policy = await CharacterCreationPolicy.LoadAsync(root);
        var skills = await StarterSkillCatalog.LoadAsync(At("ActiveSkill.shn"), At("PassiveSkill.shn"));
        var mobs = await MobCatalog.LoadAsync(root);
        var weapons = await MobWeaponCatalog.LoadAsync(root, mobs);
        var npcs = await NpcPortalCatalog.LoadAsync(At("MapInfo.shn"), At("World/NPC.txt"));
        var fields = FieldCatalog.Load(At("World/Field.txt"), npcs.Maps);
        // Preserve older isolated fixture sets; the original server directory contains this table.
        string xpPath = At("World/ChrCommon.txt");
        var experience = File.Exists(xpPath) ? CharacterExperienceCatalog.Load(xpPath) : null;
        var classStats = Directory.EnumerateFiles(At("World"), "Param*Server.txt").Any()
            ? await CharacterClassCatalog.LoadAsync(root) : null;
        var inventoryItems = File.Exists(At("ClassName.shn")) && File.Exists(At("UseClassTypeInfo.shn"))
            ? await InventoryItemCatalog.LoadAsync(root) : null;
        // Older isolated fixture sets may omit both tables; a partial pair is
        // not an authoritative state catalogue.
        bool hasMainState=File.Exists(At("AbState.shn")),hasSubState=File.Exists(At("SubAbState.shn"));
        if(hasMainState!=hasSubState) throw new InvalidDataException("Incomplete abnormal state tables");
        var abnormalStates=hasMainState ? await AbnormalStateCatalog.LoadAsync(root) : null;
        var combatSkills = File.Exists(At("ActiveSkillInfoServer.shn")) && File.Exists(At("UseClassTypeInfo.shn")) &&
            File.Exists(At("View/ActiveSkillView.shn")) ? await CombatSkillCatalog.LoadAsync(root,defaults,
                mobs.ResistanceProfiles is null ? null : abnormalStates) : null;
        var abnormalStatePolicies=File.Exists(At("AbStateSaveTypeInfo.shn"))
            ? await AbnormalStateSavePolicies.LoadAsync(root) : null;
        var mounts=await MountMovementCatalog.LoadIfPresentAsync(root);
        inventoryItems?.ConfigureClassicRiding(mounts);
        return new GameDataCatalog(characters, policy, skills, mobs, weapons, npcs, fields, experience, classStats, combatSkills, inventoryItems,
            File.Exists(xpPath)?CharacterFreeStatCatalog.Load(xpPath):null,abnormalStates,abnormalStatePolicies,
            File.Exists(xpPath)?CharacterMovementSpeed.Parse(await File.ReadAllTextAsync(xpPath)):null,
            mounts) { ActionViews = await ActionViewCatalog.LoadIfPresentAsync(root) };
    }
}

public sealed record StarterDataStatus(byte Class, string Map, int? RuntimeMapId, IReadOnlyList<string> Issues)
{
    public bool Ready => Issues.Count == 0;
}
