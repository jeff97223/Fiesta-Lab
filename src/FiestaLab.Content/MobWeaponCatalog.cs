using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

[Flags]
public enum WeaponIssue
{
    None = 0, InvertedPhysical = 1, InvertedMagical = 2,
    HitAfterSwing = 4, UnknownHitType = 8, NegativeValue = 16
}

// Raw table values: time and range units are not converted here.
// Row ID is the mob definition ID, not an independent unique attack ID.
public sealed record MobAttackDefinition(int MobId, string MobName, int Index, string Skill,
    int AttackSpeed, int BlastRate, int AttackDelay, int SwingTime, int HitTime, int AttackType,
    int MinPhysical, int MaxPhysical, int PhysicalHit, int MinMagical, int MaxMagical, int MagicalHit,
    int Range, int TargetType, int HitType, string StatusName, int StatusStrength,
    int StatusRate, int AggroInitialize)
{
    public WeaponIssue Issues =>
        (MinPhysical > MaxPhysical ? WeaponIssue.InvertedPhysical : WeaponIssue.None) |
        (MinMagical > MaxMagical ? WeaponIssue.InvertedMagical : WeaponIssue.None) |
        (HitTime > SwingTime ? WeaponIssue.HitAfterSwing : WeaponIssue.None) |
        (HitType is < 0 or > 2 ? WeaponIssue.UnknownHitType : WeaponIssue.None) |
        (AttackSpeed < 0 || BlastRate < 0 || AttackDelay < 0 || SwingTime < 0 || HitTime < 0 ||
         AttackType < 0 || MinPhysical < 0 || MaxPhysical < 0 || PhysicalHit < 0 ||
         MinMagical < 0 || MaxMagical < 0 || MagicalHit < 0 || Range < 0 || TargetType < 0 ||
         StatusStrength < 0 || StatusRate < 0 || AggroInitialize < 0
            ? WeaponIssue.NegativeValue : WeaponIssue.None);
}

public sealed class MobWeaponCatalog
{
    private readonly Dictionary<string, IReadOnlyList<MobAttackDefinition>> groups;
    public int GroupCount => groups.Count;
    public int AttackCount { get; }
    public int IssueCount { get; }
    private MobWeaponCatalog(Dictionary<string, IReadOnlyList<MobAttackDefinition>> groups)
    {
        this.groups = groups;
        AttackCount = groups.Values.Sum(g => g.Count);
        IssueCount = groups.Values.Sum(g => g.Count(x => x.Issues != WeaponIssue.None));
    }
    public IReadOnlyList<MobAttackDefinition> ForMob(string name) =>
        groups.TryGetValue(name, out var list) ? list : Array.Empty<MobAttackDefinition>();

    // Upstream MobDataBox documents index zero against players; preserve source order.
    // No fallback to a skill or a later row when the normal attack is unusable.
    // This is a catalogue lookup only, not permission to execute a combat action.
    public MobAttackDefinition? NormalAgainstPlayer(string name)
    {
        var rows = ForMob(name);
        if (rows.Count == 0) return null;
        var first = rows[0];
        return first.Skill == "-" && first.HitType is 0 or 1 &&
            first.Issues == WeaponIssue.None ? first : null;
    }

    // Read only trusted, reviewed local files; upstream reader is not hardened for hostile input.
    public static async Task<MobWeaponCatalog> LoadAsync(string folder, MobCatalog mobs)
    {
        var path = Path.Combine(folder, "MobWeapon.shn");
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        if (new FileInfo(path).Length > 16 * 1024 * 1024 || !parser.CanHandle(path))
            throw new InvalidDataException("Unexpected MobWeapon envelope");
        var tables = await parser.ReadAsync(path);
        if (tables.Count != 1) throw new InvalidDataException("Expected one MobWeapon table");
        return FromTable(tables[0], mobs);
    }

    public static MobWeaponCatalog FromTable(TableEntry table, MobCatalog mobs)
    {
        if (table.Schema.TableName != "MobWeapon" || table.Schema.SourceFormat != "shn")
            throw new InvalidDataException("Unexpected weapon table identity");
        var lists = new Dictionary<string, List<MobAttackDefinition>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in table.Rows)
        {
            int N(string key) => MobCatalog.Number(row, key);
            string S(string key, bool allowEmpty = false) =>
                row.TryGetValue(key, out var v) && v is string s && (allowEmpty || !string.IsNullOrWhiteSpace(s))
                    ? s : throw new InvalidDataException("Invalid string " + key);
            string name = S("InxName");
            int id = N("ID");
            MobDefinition mob;
            try { mob = mobs.Get(name); }
            catch (KeyNotFoundException e) { throw new InvalidDataException("Unknown weapon mob", e); }
            if (id != mob.Id) throw new InvalidDataException("Weapon ID/name mismatch");
            if (!lists.TryGetValue(mob.Name, out var list)) lists.Add(mob.Name, list = new());
            list.Add(new MobAttackDefinition(id, mob.Name, list.Count, S("Skill"),
                N("AtkSpd"), N("BlastRate"), N("AtkDly"), N("SwingTime"), N("HitTime"), N("AtkType"),
                N("MinWC"), N("MaxWC"), N("TH"), N("MinMA"), N("MaxMA"), N("MH"),
                N("Range"), N("MopAttackTarget"), N("HitType"), S("StaName", true),
                N("StaStrength"), N("StaRate"), N("AggroInitialize")));
        }
        if (lists.Count == 0) throw new InvalidDataException("Empty weapon catalogue");
        return new MobWeaponCatalog(lists.ToDictionary(k => k.Key,
            v => (IReadOnlyList<MobAttackDefinition>)v.Value.AsReadOnly(), StringComparer.OrdinalIgnoreCase));
    }
}
