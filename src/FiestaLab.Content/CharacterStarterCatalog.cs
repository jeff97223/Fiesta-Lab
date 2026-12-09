using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// One-time creation data, not a mutable inventory, SP pool or skill runtime.
public sealed record CharacterStarterKit(byte Class, int Sp, int HpStones, int SpStones, long Money,
    IReadOnlyList<StarterItem> Items, IReadOnlyList<ushort> SkillIds, ushort WeaponId, byte WeaponSlot)
{
    public bool IsValid() =>
        Class is >= 1 and <= 31 && Sp >= 0 && HpStones >= 0 && SpStones >= 0 && Money >= 0 &&
        WeaponSlot is 10 or 12 && WeaponId != ushort.MaxValue &&
        Items is { Count: > 0 and <= 128 } && Items.All(i => i is not null &&
            i.Class == Class && i.Lot > 0 && i.ItemId != ushort.MaxValue) &&
        Items.Count(i => i.ItemId == WeaponId && i.Lot == 1) == 1 &&
        SkillIds is { Count: <= 256 } && SkillIds.Distinct().Count() == SkillIds.Count;

    // Initial avatar projection only. Once real equipment changes are implemented,
    // the current equipment store must be used instead of the creation kit.
    public IReadOnlyList<ushort> InitialEquipment()
    {
        if (!IsValid()) throw new InvalidDataException("Invalid starter kit");
        var result = Enumerable.Repeat(ushort.MaxValue, 20).ToArray();
        result[WeaponSlot == 12 ? 2 : 4] = WeaponId;
        return Array.AsReadOnly(result);
    }
}

public sealed class CharacterStarterCatalog
{
    private readonly Dictionary<byte, CharacterStarterKit> kits;
    private readonly Dictionary<int, (int Class, int Equip)> itemDefinitions;
    public CharacterCreationCatalog Defaults { get; }
    private CharacterStarterCatalog(CharacterCreationCatalog defaults, Dictionary<byte, CharacterStarterKit> kits,
        Dictionary<int, (int Class, int Equip)> itemDefinitions)
    {
        Defaults = defaults;
        this.kits = kits;
        this.itemDefinitions = itemDefinitions;
    }

    // Only items actually referenced by the loaded creation data. No hardcoded weapon IDs.
    public (int Class, int Equip)? FindItemDefinition(ushort id) =>
        itemDefinitions.TryGetValue(id, out var item) ? item : null;

    public CharacterStarterKit? Find(byte characterClass) => kits.GetValueOrDefault(characterClass);

    // Reuse the pinned SHN reader already used by the mob catalog.
    // Only reviewed data files are accepted in this test-server pipeline.
    public static async Task<CharacterStarterCatalog> LoadAsync(CharacterCreationCatalog defaults, string itemInfoPath)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        if (new FileInfo(itemInfoPath).Length > 16 * 1024 * 1024 ||
            !parser.CanHandle(itemInfoPath))
            throw new InvalidDataException("Unexpected ItemInfo SHN envelope");
        var tables = await parser.ReadAsync(itemInfoPath);
        if (tables.Count != 1 || tables[0].Schema.TableName != "ItemInfo" ||
            tables[0].Schema.SourceFormat != "shn")
            throw new InvalidDataException("Expected ItemInfo table");

        var ordinary = defaults.Starts.Where(s => s.Level == 1 && s.Experience == 0).ToArray();
        var classIds = ordinary.Select(s => s.Class).ToHashSet();
        var wanted = defaults.Items.Where(i => classIds.Contains(i.Class)).Select(i => (int)i.ItemId).ToHashSet();
        var definitions = new Dictionary<int, (int Class, int Equip)>();
        foreach (var row in tables[0].Rows)
        {
            int id = MobCatalog.Number(row, "ID");
            if (!wanted.Contains(id)) continue;
            if (!definitions.TryAdd(id, (MobCatalog.Number(row, "Class"), MobCatalog.Number(row, "Equip"))))
                throw new InvalidDataException("Duplicate starter item definition");
        }

        var kits = new Dictionary<byte, CharacterStarterKit>();
        foreach (var start in ordinary)
        {
            var items = defaults.Items.Where(i => i.Class == start.Class).ToArray();
            StarterItem? weapon = null;
            byte weaponSlot = 0;
            foreach (var item in items)
            {
                if (!definitions.TryGetValue(item.ItemId, out var definition))
                    throw new InvalidDataException("Missing starter item definition");
                if (weapon is not null || definition.Class != 5) continue;
                if (definition.Equip is not (10 or 12) || item.Lot != 1)
                    throw new InvalidDataException("Unsupported starter weapon");
                weapon = item;
                weaponSlot = (byte)definition.Equip;
            }
            if (weapon is null) throw new InvalidDataException("Missing starter weapon");
            var kit = new CharacterStarterKit(start.Class, start.Sp, start.HpStones, start.SpStones, start.Money,
                Array.AsReadOnly(items),
                Array.AsReadOnly(defaults.Skills.Where(s => s.Class == start.Class)
                    .Select(s => s.SkillId).Distinct().ToArray()),
                weapon.ItemId, weaponSlot);
            if (!kit.IsValid()) throw new InvalidDataException("Invalid starter kit");
            kits.Add(start.Class, kit);
        }
        return new CharacterStarterCatalog(defaults, kits, definitions);
    }
}
