using System.Data;
using System.Globalization;
using System.Text.Json;

namespace FiestaLab.GmStudio.Data;

public enum FilterOperator { Contains, Equals, NotEquals, GreaterOrEqual, LessOrEqual, IsEmpty, IsNull }
public sealed record ColumnFilter(string Column, FilterOperator Operator, string Value);
public sealed record IdentityHit(TableRef Source, string Field, string Value, string Id, string InxName, string Name);
public sealed record IdentityResults(IReadOnlyList<IdentityHit> Hits, bool Truncated);

public static class AdvancedQuery
{
    // All conditions are ANDed; the quick search remains an additional condition.
    public static DataTable Filter(DataTable input, string quick, string? quickColumn, bool exact,
        IReadOnlyList<ColumnFilter> conditions)
    {
        if (conditions.Count == 0) return ExplorerData.Filter(input, quick, quickColumn, exact);
        var predicates = conditions.Select(condition => Compile(input, condition)).ToArray();
        var quickCols = quickColumn is null ? input.Columns.Cast<DataColumn>().ToArray() : [input.Columns[quickColumn] ?? throw new ArgumentException("Unknown quick column")];
        var result = input.Clone();
        result.BeginLoadData();
        foreach (DataRow row in input.Rows)
            if (predicates.All(p => p(row)) && (quick.Length == 0 || quickCols.Any(c => row[c] is not DBNull &&
                (exact ? ExplorerData.Display(row[c]).Equals(quick, StringComparison.OrdinalIgnoreCase) :
                    ExplorerData.Display(row[c]).Contains(quick, StringComparison.OrdinalIgnoreCase)))))
                result.ImportRow(row);
        result.EndLoadData();
        return result;
    }

    private static Func<DataRow, bool> Compile(DataTable table, ColumnFilter condition)
    {
        var col = table.Columns[condition.Column] ?? throw new ArgumentException($"Colonne inconnue : {condition.Column}");
        bool numeric = condition.Operator is FilterOperator.GreaterOrEqual or FilterOperator.LessOrEqual;
        decimal target = 0;
        if (numeric && !decimal.TryParse(condition.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out target))
            throw new ArgumentException("Nombre attendu (séparateur décimal : point).");
        return row =>
        {
            object obj = row[col];
            if (condition.Operator == FilterOperator.IsNull) return obj is DBNull;
            if (obj is DBNull) return false;
            string text = ExplorerData.Display(obj);
            if (numeric)
            {
                if (obj is byte[] || !decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)) return false;
                return condition.Operator == FilterOperator.GreaterOrEqual ? number >= target : number <= target;
            }
            return condition.Operator switch
            {
                FilterOperator.Contains => text.Contains(condition.Value, StringComparison.OrdinalIgnoreCase),
                FilterOperator.Equals => text.Equals(condition.Value, StringComparison.OrdinalIgnoreCase),
                FilterOperator.NotEquals => !text.Equals(condition.Value, StringComparison.OrdinalIgnoreCase),
                FilterOperator.IsEmpty => text.Length == 0,
                _ => false
            };
        };
    }

    public static DataTable Details(DataRow row)
    {
        var result = new DataTable("Fiche");
        result.Columns.Add("Champ"); result.Columns.Add("Valeur"); result.Columns.Add("Colonne source");
        foreach (DataColumn c in row.Table.Columns)
            if (c.ColumnName != "__gm_hit") result.Rows.Add(c.Caption, row[c] is DBNull ? "(NULL)" : ExplorerData.Display(row[c]), c.Ordinal + 1);
        return result;
    }
}

// Session-only secondary identity index. No writes to the catalogue or imported DB.
// Only projected identity columns are read, never the huge raw blobs/scripts.
public sealed class IdentityIndex
{
    private readonly Dictionary<string, List<IdentityHit>> exact = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> Errors { get; private set; } = [];
    public int IndexedValues { get; private set; }
    public int IndexedTables { get; private set; }

    private static readonly HashSet<string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        "ID", "InxName", "Name", "MapName", "MobName", "ItemID", "MobID", "SkillID", "QuestID",
        "ItemRef", "MobInx", "MobIndex", "ItemIndex", "ItemIdent", "MapIDClient", "MoverIDX",
        "ClassID", "acEngName", "acLocalName"
    };

    public static IdentityIndex Build(IEnumerable<TableRef> sources)
    {
        var result = new IdentityIndex();
        var errors = new List<string>();
        foreach (var source in sources)
        {
            try
            {
                using var c = ExplorerData.Open(source.Database);
                using var q = c.CreateCommand();
                q.CommandText = "SELECT * FROM " + ExplorerData.Q(source.Name) + " LIMIT 0";
                var columns = new List<(string Key, string Name)>();
                using (var r = q.ExecuteReader())
                    for (int i = 0; i < r.FieldCount; i++) columns.Add((r.GetName(i), r.GetName(i)));
                if (source.Imported)
                {
                    var meta = JsonSerializer.Deserialize<ColumnInfo[]>(LocalIndex.Find(source.Database, source.Name).Columns)!;
                    columns = meta.Select(x => ("c" + x.Position, x.Name)).ToList();
                }
                var selected = columns.Where(x => Fields.Contains(x.Name)).ToArray();
                if (selected.Length == 0) continue;
                q.CommandText = "SELECT " + string.Join(",", selected.Select(x => ExplorerData.Q(x.Key))) + " FROM " + ExplorerData.Q(source.Name);
                using var values = q.ExecuteReader();
                int id = Unique("ID"), inx = Unique("InxName"), name = Unique("Name");
                int Unique(string field)
                {
                    var matches = Enumerable.Range(0, selected.Length).Where(i => selected[i].Name.Equals(field, StringComparison.OrdinalIgnoreCase)).ToArray();
                    return matches.Length == 1 ? matches[0] : -1;
                }
                while (values.Read())
                {
                    string Get(int i) => i < 0 || values.IsDBNull(i) ? "" : ExplorerData.Display(values.GetValue(i));
                    string rowId = Get(id), rowInx = Get(inx), rowName = Get(name);
                    for (int i = 0; i < selected.Length; i++)
                    {
                        string value = Get(i);
                        if (value.Length == 0) continue;
                        if (!result.exact.TryGetValue(value, out var hits)) result.exact[value] = hits = [];
                        hits.Add(new(source, selected[i].Name, value, rowId, rowInx, rowName));
                        result.IndexedValues++;
                    }
                }
                result.IndexedTables++;
            }
            catch (Exception e) { errors.Add(source.Label + ": " + e.Message); }
        }
        result.Errors = errors.AsReadOnly();
        return result;
    }

    public IdentityResults Search(string term, bool whole, int limit = 5000)
    {
        if (limit <= 0) throw new ArgumentOutOfRangeException(nameof(limit));
        if (term.Length == 0) return new([], false);
        IEnumerable<IdentityHit> hits = whole
            ? exact.TryGetValue(term, out var matches) ? matches : []
            : exact.Where(p => p.Key.Contains(term, StringComparison.OrdinalIgnoreCase)).SelectMany(p => p.Value);
        var list = hits.Take(limit + 1).ToList();
        bool truncated = list.Count > limit;
        if (truncated) list.RemoveAt(limit);
        return new(list, truncated);
    }
}
