using System.Globalization;
using System.Text;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;
using FiestaLab.Core;

namespace FiestaLab.Content;

public sealed record DropGroupRow(string Group, string ItemReference, int MinLot, int MaxLot,
    IReadOnlyList<int> UpgradeWeights);
public sealed record MobDropRule(string Group, long RawRate, int MinUpgrade, int MaxUpgrade, string Rule, int Num);
public sealed record MobDropRow(string Map, string Mob, int MinLevel, int MaxLevel, IReadOnlyList<MobDropRule> Rules)
{
    public int AbStateCount { get; init; }
}
public sealed record ResolvedDropCandidate(MobDropRow Row, MobDropRule Rule, DropGroupRow Group,
    InventoryItemDefinition Item);

/// <summary>Original symbolic drop data. This resolves names, not original random selection semantics.</summary>
public sealed class MonsterDropCatalog
{
    private readonly Dictionary<string, DropGroupRow[]> groups;
    private readonly Dictionary<string, InventoryItemDefinition[]> members;
    private readonly Dictionary<string, MobDropRow[]> mobs;
    private readonly InventoryItemCatalog items;
    public int GroupCount => groups.Count;
    public int GroupRowCount => groups.Values.Sum(g => g.Length);
    public int MobRowCount => mobs.Values.Sum(g => g.Length);
    public int MembershipGroupCount => members.Count;
    public IReadOnlyList<string> UnresolvedGroups { get; }
    public IReadOnlyList<string> UnresolvedItemReferences { get; }
    public IReadOnlyList<ushort> NameMismatchIds { get; }

    private MonsterDropCatalog(Dictionary<string, DropGroupRow[]> groups,
        Dictionary<string, InventoryItemDefinition[]> members, Dictionary<string, MobDropRow[]> mobs,
        InventoryItemCatalog items, HashSet<ushort> mismatches)
    {
        this.groups = groups; this.members = members; this.mobs = mobs; this.items = items;
        NameMismatchIds = Array.AsReadOnly(mismatches.Order().ToArray());
        UnresolvedGroups = mobs.Values.SelectMany(x => x).SelectMany(x => x.Rules)
            .Where(x => x.RawRate > 0 && !groups.ContainsKey(x.Group)).Select(x => x.Group)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        UnresolvedItemReferences = groups.Values.SelectMany(x => x).Select(x => x.ItemReference)
            .Where(x => ResolveItems(x).Count == 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool Named(string name) => !string.IsNullOrWhiteSpace(name) && name != "-";
    public IReadOnlyList<InventoryItemDefinition> ResolveItems(string reference)
    {
        // Zone.c dilig_StoreItem first resolves an exact item index; only on
        // failure does it expand DropGroupA/B. Do not mix the two paths.
        if (items.FindByIndex(reference) is { } exact)
            return NameMismatchIds.Contains(exact.Id) ? Array.Empty<InventoryItemDefinition>() : new[] { exact };
        return members.TryGetValue(reference, out var group) ?
            Array.AsReadOnly(group) : Array.Empty<InventoryItemDefinition>();
    }

    public IReadOnlyList<MobDropRow> RowsFor(string mob) =>
        mobs.TryGetValue(mob, out var rows) ? Array.AsReadOnly(rows) : Array.Empty<MobDropRow>();

    // Explicit caller selection from positive-rate source rows. Do not equate raw rate to probability,
    // or interpret level, rule, upgrade or quantity semantics as proven original game logic.
    public IReadOnlyList<ResolvedDropCandidate> Candidates(string mob, string map)
    {
        var result = new List<ResolvedDropCandidate>();
        foreach (var row in RowsFor(mob).Where(r => r.Map == "-" || r.Map.Equals(map, StringComparison.OrdinalIgnoreCase)))
            foreach (var rule in row.Rules.Where(r => r.RawRate > 0))
                if (groups.TryGetValue(rule.Group, out var entries))
                    foreach (var group in entries)
                        foreach (var item in ResolveItems(group.ItemReference))
                            result.Add(new(row, rule, group, item));
        return result.AsReadOnly();
    }

    // Zone.c dilfs_ItemDrop/dilfs_Drop selects a species table by boss
    // abnormal-state count and matches MapArea against breeder group, NOT map name.
    // The ordinary P1 path supplies state 0, no premium/buff and default field bonus 1000.
    public IReadOnlyList<MobDropRow> MatchingRows(string mob, string? breederGroup, int abStateCount)
        => RowsFor(mob).Where(row => row.AbStateCount == abStateCount &&
            (row.Map == "-" || row.Map.Equals(breederGroup, StringComparison.OrdinalIgnoreCase))).ToArray();

    // Two independent gates, as seen in dilfs_DropByRate. Thresholds, rather than
    // rounded percentages, preserve the original integer comparisons.
    public static bool PassRateGate(MobDropRule rule, int playerLevel, int mobLevel,
        int levelRoll, int rateRoll, int fieldBonus=1000, int chargedBonus=0, int abstateBonus=0)
    {
        if (levelRoll is <0 or >=1000 || rateRoll is <0 or >=1000000)
            throw new ArgumentOutOfRangeException(nameof(levelRoll));
        if (rule.Rule != "r" || rule.RawRate <= 0 || rule.Num == 0) return false;
        long diff=(long)playerLevel-mobLevel;
        long levelThreshold=(diff<0 ? 1000 : (10-diff)*100)+chargedBonus;
        long rateThreshold=checked((long)fieldBonus+chargedBonus+abstateBonus)*rule.RawRate/1000;
        return levelRoll<levelThreshold && rateRoll<rateThreshold;
    }

    // Only the plain (unupgraded) item path currently has a representation in the inventory.
    // The host chooses the candidate and a quantity; this is not a retail loot roller.
    public static MapItemReward? PlainReward(ResolvedDropCandidate candidate, int lot)
    {
        if (candidate.Rule.MinUpgrade != 0 || candidate.Rule.MaxUpgrade != 0 ||
            candidate.Group.UpgradeWeights.Count == 0 || candidate.Group.UpgradeWeights[0] <= 0 ||
            lot < candidate.Group.MinLot || lot > candidate.Group.MaxLot || lot <= 0) return null;
        return new(candidate.Item.Id, lot);
    }

    public static async Task<MonsterDropCatalog> LoadAsync(string directory, InventoryItemCatalog items)
    {
        string serverPath = Path.Combine(directory, "ItemInfoServer.shn");
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        if (new FileInfo(serverPath).Length is <=36 or >16*1024*1024 || !parser.CanHandle(serverPath))
            throw new InvalidDataException("Unexpected ItemInfoServer envelope");
        var tables = await parser.ReadAsync(serverPath);
        if (tables.Count != 1) throw new InvalidDataException("Expected ItemInfoServer table");
        string Read(string name)
        {
            string path = Path.Combine(directory, "World", name);
            if (new FileInfo(path).Length is <=0 or >8*1024*1024)
                throw new InvalidDataException("Unexpected drop text size");
            // Structural fields are ASCII in the reviewed files; comments use different encodings.
            // Latin1 preserves bytes without requiring a uniform encoding for comments.
            return File.ReadAllText(path, Encoding.Latin1);
        }
        return FromData(items, tables[0], Read("ItemDropGroup.txt"), Read("ItemDropTable.txt"));
    }

    public static MonsterDropCatalog FromData(InventoryItemCatalog items, TableEntry server,
        string groupText, string dropText)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (server.Schema.TableName != "ItemInfoServer" || server.Schema.SourceFormat != "shn")
            throw new InvalidDataException("Unexpected item server table");
        var membership = new Dictionary<string, Dictionary<ushort, InventoryItemDefinition>>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<int>();
        var mismatches = new HashSet<ushort>();
        foreach (var row in server.Rows)
        {
            int id = MobCatalog.Number(row, "ID");
            if (!ids.Add(id)) throw new InvalidDataException("Duplicate ItemInfoServer ID");
            if (id < 0 || id >= ushort.MaxValue || items.Find((ushort)id) is not { } item) continue;
            if (!row.TryGetValue("InxName", out var name) || name is not string index)
                throw new InvalidDataException("Missing ItemInfoServer index");
            // NA2016 contains one known divergence (9157). Report all mismatches;
            // do not infer server group membership for an uncertain join.
            if (!index.Equals(item.IndexName, StringComparison.OrdinalIgnoreCase))
            {
                mismatches.Add((ushort)id);
                continue;
            }
            foreach (string column in new[] {"DropGroupA","DropGroupB"})
            {
                if (!row.TryGetValue(column, out var raw) || raw is not string group)
                    throw new InvalidDataException("Missing " + column);
                if (!Named(group)) continue;
                if (!membership.TryGetValue(group, out var list)) membership[group] = list = new();
                list[item.Id] = item;
            }
        }

        static int Num(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
        static long Rate(string text) => long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
        static string[] Fields(string line) => line.Split('\t').Select(x => x.Trim()).ToArray();
        static (string[] Header, List<string[]> Rows) ReadTable(string text, string expected)
        {
            string[]? header = null;
            bool table = false;
            var rows = new List<string[]>();
            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line)
            {
                var cells = Fields(line.TrimStart('\uFEFF'));
                if (cells[0] == "#TABLE")
                {
                    if (table || cells.Length < 2 || cells[1] != expected)
                        throw new InvalidDataException("Unexpected drop table: " + expected);
                    table = true;
                }
                else if (cells[0] == "#COLUMNNAME")
                {
                    if (!table || header is not null) throw new InvalidDataException("Invalid drop header");
                    header = cells.Skip(1).TakeWhile(x => x != ";" && x.Length != 0).ToArray();
                }
                else if (cells[0] == "#RECORD")
                {
                    if (header is null || cells.Length < header.Length + 1)
                        throw new InvalidDataException("Truncated drop row");
                    rows.Add(cells.Skip(1).Take(header.Length).ToArray());
                }
            }
            if (header is null || rows.Count == 0) throw new InvalidDataException("Empty drop table " + expected);
            return (header, rows);
        }
        static int At(string[] header, string name)
        {
            int index = Array.IndexOf(header, name);
            if (index < 0) throw new InvalidDataException("Missing drop column " + name);
            return index;
        }

        var gt = ReadTable(groupText, "ItemDropGroup");
        var groupIndex = At(gt.Header,"ItemGroupIdx"); var itemIndex = At(gt.Header,"ItemID");
        var min = At(gt.Header,"MinQtty"); var max = At(gt.Header,"MaxQtty");
        int[] upgrades = Enumerable.Range(0,16).Select(i => At(gt.Header,$"Upgrade{i:D2}")).ToArray();
        var groupRows = gt.Rows.Select(r => new DropGroupRow(r[groupIndex],r[itemIndex],Num(r[min]),Num(r[max]),
            Array.AsReadOnly(upgrades.Select(i => Num(r[i])).ToArray()))).ToArray();
        if (groupRows.Any(r => !Named(r.Group) || !Named(r.ItemReference) || r.MinLot <= 0 || r.MaxLot < r.MinLot))
            throw new InvalidDataException("Invalid drop group row");

        var dt = ReadTable(dropText, "ItemGroup");
        int map = At(dt.Header,"MapArea"), mob = At(dt.Header,"MobId"), low = At(dt.Header,"MinLevel"), high = At(dt.Header,"MaxLevel");
        int state = Array.IndexOf(dt.Header,"AbStateCnt"); // older synthetic fixtures predate this column
        var columns = Enumerable.Range(1,45).Select(i => new {
            Name=At(dt.Header,$"DrItem{i}"), Rate=At(dt.Header,$"DrItem{i}R"),
            Min=At(dt.Header,$"UpGradeMin{i:D2}"), Max=At(dt.Header,$"UpGradeMax{i:D2}"),
            Rule=At(dt.Header,$"Rule{i}"), Num=At(dt.Header,$"Num{i}")
        }).ToArray();
        var mobRows = dt.Rows.Select(r => new MobDropRow(r[map],r[mob],Num(r[low]),Num(r[high]),
            Array.AsReadOnly(columns.Where(x => Named(r[x.Name]))
                .Select(x => new MobDropRule(r[x.Name],Rate(r[x.Rate]),Num(r[x.Min]),Num(r[x.Max]),r[x.Rule],Num(r[x.Num])))
                .ToArray())) { AbStateCount = state < 0 ? 0 : Num(r[state]) }).ToArray();
        return new MonsterDropCatalog(groupRows.GroupBy(x => x.Group,StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key,g => g.ToArray(),StringComparer.OrdinalIgnoreCase),
            membership.ToDictionary(x => x.Key,x => x.Value.Values.OrderBy(i => i.Id).ToArray(),StringComparer.OrdinalIgnoreCase),
            mobRows.GroupBy(x => x.Mob,StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key,g => g.ToArray(),StringComparer.OrdinalIgnoreCase),items,mismatches);
    }
}
