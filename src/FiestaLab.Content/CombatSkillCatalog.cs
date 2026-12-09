using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// The first executable family is a single-enemy magical strike (instant or timed cast).
// Unsupported effects are not reinterpreted as damage. All numeric gameplay values come from files.
public sealed record InstantMagicSkill(ushort Id, string IndexName, int DemandLevel, int UseClass,
    int Sp, int Range, int CooldownMs, int CooldownGroup, int GroupCooldownMs,
    int Minimum, int Maximum, int MinimumRate, int MaximumRate,
    int HitRate, int AggroRate, int SwingTimeMs, int HitTimeMs)
{
    public int CastTimeMs { get; init; }
    public bool IsMovingSkill { get; init; }
}

public readonly record struct MagicWeaponPower(int Minimum, int Maximum);

public sealed class CombatSkillCatalog
{
    private readonly Dictionary<ushort, InstantMagicSkill> skills;
    private readonly Dictionary<int, HashSet<int>> classes;
    private readonly Dictionary<ushort, MagicWeaponPower> weapons;
    private CombatSkillCatalog(Dictionary<ushort, InstantMagicSkill> skills,
        Dictionary<int, HashSet<int>> classes, Dictionary<ushort, MagicWeaponPower> weapons)
    {
        this.skills = skills;
        this.classes = classes;
        this.weapons = weapons;
    }

    public InstantMagicSkill? Find(ushort id) => skills.GetValueOrDefault(id);
    public bool CanUse(InstantMagicSkill skill, int characterClass, int level) =>
        level >= skill.DemandLevel && classes.TryGetValue(skill.UseClass, out var set) && set.Contains(characterClass);
    public MagicWeaponPower? Weapon(ushort id) => weapons.TryGetValue(id, out var value) ? value : null;

    public static async Task<CombatSkillCatalog> LoadAsync(string directory, CharacterCreationCatalog defaults)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        async Task<TableEntry> Read(string name)
        {
            string path = Path.Combine(directory, name + ".shn");
            if (new FileInfo(path).Length is <= 36 or > 16 * 1024 * 1024 || !parser.CanHandle(path))
                throw new InvalidDataException("Invalid combat skill data: " + name);
            var tables = await parser.ReadAsync(path);
            if (tables.Count != 1 || tables[0].Schema.TableName != Path.GetFileName(name))
                throw new InvalidDataException("Unexpected combat skill table: " + name);
            return tables[0];
        }
        var active = await Read("ActiveSkill");
        var server = await Read("ActiveSkillInfoServer");
        var view = await Read("View/ActiveSkillView");
        var matrix = await Read("UseClassTypeInfo");
        var items = await Read("ItemInfo");
        return FromTables(defaults,active,server,view,matrix,items);
    }

    public static CombatSkillCatalog FromTables(CharacterCreationCatalog defaults,TableEntry active,
        TableEntry server,TableEntry view,TableEntry matrix,TableEntry items)
    {
        var wanted = defaults.Skills.Select(s => (int)s.SkillId).ToHashSet();
        static int N(Dictionary<string, object?> row, string name) => MobCatalog.Number(row, name);
        static string S(Dictionary<string, object?> row, string name) =>
            row.TryGetValue(name, out var raw) && raw is string value ? value :
            throw new InvalidDataException("Missing skill text: " + name);
        static Dictionary<int, Dictionary<string, object?>> Unique(TableEntry t) =>
            t.Rows.GroupBy(r => N(r,"ID")).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
        var activeRows = Unique(active);
        var serverRows = Unique(server);
        var viewRows = Unique(view);
        var definitions = new Dictionary<ushort, InstantMagicSkill>();
        foreach (int id in wanted)
        {
            if (!activeRows.TryGetValue(id, out var a) || !serverRows.TryGetValue(id, out var s) ||
                !viewRows.TryGetValue(id, out var v)) continue;
            string name = S(a, "InxName");
            if (name != S(s, "InxName") || name != S(v, "InxName")) continue;
            // Do not turn heals, buffs, item skills or field/area casts into a single-target strike.
            if (N(s,"SkillHitType") != 1 || N(a,"First") != 0 || N(a,"Last") != 0 ||
                N(a,"EffectType") != 1 || N(a,"Area") != 0 || N(a,"TargetNumber") != 1 ||
                N(a,"Range") <= 0 ||
                N(a,"HP") != 0 || N(a,"HPRate") != 0 || N(a,"LP") != 0 || N(a,"SPRate") != 0 ||
                N(a,"UseItem") != 0 || N(a,"DemandItem1") != 0 || N(a,"DemandItem2") != 0 ||
                N(a,"DemandSoul") != 0 || N(a,"HitID") != 0 ||
                N(a,"MinWC") != 0 || N(a,"MaxWC") != 0 || N(a,"MinWCRate") != 0 || N(a,"MaxWCRate") != 0 ||
                new[]{"A","B","C","D"}.Any(k => S(a,"StaName"+k) != "-" && S(a,"StaName"+k) != "") ||
                new[]{"A","B","C","D","E"}.Any(k => N(a,"SpecialIndex"+k) != 0)) continue;
            int demand = N(v,"uiDemandLv"), min = N(a,"MinMA"), max = N(a,"MaxMA");
            int minRate = N(a,"MinMARate"), maxRate = N(a,"MaxMARate");
            if (demand <= 0 || min < 0 || max < min || minRate < 0 || maxRate < 0 ||
                (max == 0 && maxRate == 0)) continue;
            var skill = new InstantMagicSkill((ushort)id,name,demand,N(a,"UseClass"),N(a,"SP"),N(a,"Range"),
                N(a,"DlyTime"),N(a,"DlyGroupNum"),N(a,"DlyTimeGroup"),min,max,minRate,maxRate,
                N(s,"SkilMaHitRate"),N(s,"AggroPerDamage"),N(s,"SwingTime"),N(s,"HitTime"))
                { CastTimeMs=N(a,"CastTime"), IsMovingSkill=N(a,"IsMovingSkill")!=0 };
            if (skill.CastTimeMs < 0 || skill.Sp < 0 || skill.Range > 1_000_000 || skill.CooldownMs < 0 ||
                skill.CooldownGroup < 0 || skill.CooldownGroup > ushort.MaxValue || skill.GroupCooldownMs < 0 ||
                skill.HitRate < 0 || skill.AggroRate < 0 || skill.SwingTimeMs <= 0 || skill.HitTimeMs < 0)
                throw new InvalidDataException("Invalid instant magic skill: " + name);
            definitions.Add(skill.Id, skill);
        }
        var columns = matrix.Schema.Columns.Where(c => c.Name != "UseClass").Select(c => c.Name).ToArray();
        var allows = matrix.Rows.ToDictionary(r => N(r,"UseClass"),
            r => columns.Select((name,i) => (name,id:i+1)).Where(x => N(r,x.name) != 0).Select(x => x.id).ToHashSet());
        var powers = new Dictionary<ushort, MagicWeaponPower>();
        foreach (var (id,row) in Unique(items))
        {
            if (id < 0 || id >= ushort.MaxValue || N(row,"Class") != 5) continue;
            int min = N(row,"MinMA"), max = N(row,"MaxMA");
            if (min >= 0 && max >= min) powers.Add((ushort)id,new(min,max));
        }
        return new(definitions,allows,powers);
    }
}
