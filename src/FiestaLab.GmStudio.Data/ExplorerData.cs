using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FiestaLab.GmStudio.Shn;
using Microsoft.Data.Sqlite;

namespace FiestaLab.GmStudio.Data;

public sealed record TableRef(string Database, string Name, string Label, bool Imported = false, string Details = "");
public sealed record ColumnInfo(int Position, string Name, uint TypeCode, int Width, string Interpretation);
public sealed record SourceInfo(long Id, string Side, string Version, string Path, string Hash, string Name, int Rows, string Columns, string Encoding);
public sealed record ImportResult(string File, bool Success, bool Existing, string Message);

public static class ExplorerData
{
    internal static string Q(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    internal static SqliteConnection Open(string path, bool writable = false)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path),
            Mode = writable ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();
        if (!writable)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA query_only=ON; PRAGMA trusted_schema=OFF;";
            command.ExecuteNonQuery();
        }
        return connection;
    }
    public static IReadOnlyList<TableRef> Tables(string database)
    {
        using var c = Open(database);
        using var q = c.CreateCommand();
        q.CommandText = "SELECT name FROM sqlite_schema WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var r = q.ExecuteReader();
        var result = new List<TableRef>();
        while (r.Read()) result.Add(new(database, r.GetString(0), r.GetString(0)));
        return result;
    }
    public static DataTable Load(TableRef table)
    {
        using var c = Open(table.Database);
        using var q = c.CreateCommand();
        q.CommandText = "SELECT * FROM " + Q(table.Name);
        using var r = q.ExecuteReader();
        var result = new DataTable(table.Label) { Locale = CultureInfo.InvariantCulture };
        // SQLite is dynamically typed: retain actual values rather than coercing
        // all rows to the inferred type of the first row.
        for (int i = 0; i < r.FieldCount; i++) result.Columns.Add(r.GetName(i), typeof(object));
        result.BeginLoadData();
        while (r.Read())
        {
            var values = new object[r.FieldCount];
            r.GetValues(values);
            result.Rows.Add(values);
        }
        result.EndLoadData();
        if (table.Imported)
        {
            var source = LocalIndex.Find(table.Database, table.Name);
            var cols = JsonSerializer.Deserialize<ColumnInfo[]>(source.Columns)!;
            foreach (var col in cols)
                {
                    var dc = result.Columns["c" + col.Position]!;
                    dc.Caption = Label(col.Name, col.Position, col.TypeCode, col.Width);
                    dc.ExtendedProperties["OriginalName"] = col.Name;
                }
        }
        return result;
    }
    public static string Label(string name, int position, uint type, int width) =>
        $"{(string.IsNullOrWhiteSpace(name) ? "(sans nom)" : name)} [{position}; t{type}; {width}]";

    public static DataTable FromShn(ShnTable table, Encoding? encoding = null)
    {
        var result = new DataTable(Path.GetFileName(table.Source)) { Locale = CultureInfo.InvariantCulture };
        result.Columns.Add("Ligne", typeof(int));
        foreach (var col in table.Columns)
        {
            var dc = result.Columns.Add("c" + col.Position, typeof(object));
            dc.Caption = Label(col.Name, col.Position, col.TypeCode, col.Width);
            dc.ExtendedProperties["OriginalName"] = col.Name;
        }
        result.BeginLoadData();
        foreach (var row in table.Rows)
        {
            var values = new object[row.Cells.Count + 1];
            values[0] = row.Position;
            for (int i = 0; i < row.Cells.Count; i++) values[i + 1] = row.Cells[i].Value(encoding);
            result.Rows.Add(values);
        }
        result.EndLoadData();
        return result;
    }

    public static string Display(object? value) => value switch
    {
        null or DBNull => "",
        byte[] bytes => Convert.ToHexString(bytes),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? "",
        _ => value.ToString() ?? ""
    };
    public static string OriginalName(DataColumn column)
    {
        if (column.ExtendedProperties["OriginalName"] is string name) return name;
        return column.ColumnName;
    }
    public static DataTable Filter(DataTable input, string query, string? columnName = null, bool exact = false)
    {
        if (string.IsNullOrEmpty(query)) return input;
        var cols = columnName is null ? input.Columns.Cast<DataColumn>().ToArray() : [input.Columns[columnName]!];
        var result = input.Clone();
        result.BeginLoadData();
        foreach (DataRow row in input.Rows)
            if (cols.Any(col => row[col] is not DBNull && Matches(Display(row[col]), query, exact)))
                result.ImportRow(row);
        result.EndLoadData();
        return result;
    }
    private static bool Matches(string value, string query, bool exact) =>
        exact ? value.Equals(query, StringComparison.OrdinalIgnoreCase) :
        value.Contains(query, StringComparison.OrdinalIgnoreCase);


    public static DataTable CompareRows(DataTable left, DataTable right, string key, string value)
    {
        static DataRow Unique(DataTable table, string key, string value)
        {
            var cols = table.Columns.Cast<DataColumn>().Where(c => OriginalName(c).Equals(key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (cols.Length != 1) throw new InvalidDataException($"{table.TableName}: clé {key} absente ou ambiguë.");
            var matches = table.Rows.Cast<DataRow>().Where(r => r[cols[0]] is not DBNull &&
                Display(r[cols[0]]).Equals(value, StringComparison.Ordinal)).Take(2).ToArray();
            if (matches.Length != 1) throw new InvalidDataException($"{table.TableName}: {key}={value}, {(matches.Length == 0 ? "aucune ligne" : "plusieurs lignes")}. Aucun rapprochement forcé.");
            return matches[0];
        }
        var a = Unique(left, key, value);
        var b = Unique(right, key, value);
        var result = new DataTable("Comparaison");
        result.Columns.Add("Champ"); result.Columns.Add("Source A"); result.Columns.Add("Source B"); result.Columns.Add("État");
        // Compare only unambiguous original names; retain every ambiguous or
        // unnamed field as a separate source-only entry, never assume alignment.
        var lc = left.Columns.Cast<DataColumn>().ToArray();
        var rc = right.Columns.Cast<DataColumn>().ToArray();
        var used = new HashSet<DataColumn>();
        static string Show(object obj) => obj is DBNull ? "(NULL)" : Display(obj);
        static bool Equal(object a, object b) =>
            a is DBNull || b is DBNull ? a is DBNull && b is DBNull :
            a is byte[] ba && b is byte[] bb ? ba.AsSpan().SequenceEqual(bb) :
            a is string sa && b is string sb ? sa == sb :
            a is string || b is string || a is byte[] || b is byte[] ? false : Display(a) == Display(b);
        foreach (var col in lc)
        {
            string name = OriginalName(col);
            var matches = rc.Where(c => OriginalName(c) == name).ToArray();
            if (!string.IsNullOrWhiteSpace(name) && lc.Count(c => OriginalName(c) == name) == 1 && matches.Length == 1)
            {
                var other = matches[0]; used.Add(other);
                result.Rows.Add(name, Show(a[col]), Show(b[other]), Equal(a[col], b[other]) ? "Identique" : "Différent");
            }
            else result.Rows.Add(col.Caption, Show(a[col]), "(non rapproché)", "A uniquement / ambigu");
        }
        foreach (var col in rc.Where(c => !used.Contains(c)))
            result.Rows.Add(col.Caption, "(non rapproché)", Show(b[col]), "B uniquement / ambigu");
        return result;
    }

    public static void ExportCsv(DataTable table, string path)
    {
        // Never allow an export to overwrite an existing original or catalogue.
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var w = new StreamWriter(file, new UTF8Encoding(true));
        static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        w.WriteLine(string.Join(",", table.Columns.Cast<DataColumn>().Select(c => Csv(c.Caption))));
        foreach (DataRow row in table.Rows)
            w.WriteLine(string.Join(",", row.ItemArray.Select(v => Csv(Display(v)))));
    }
}

public static class LocalIndex
{
    private static void Execute(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = sql;
        q.ExecuteNonQuery();
    }
    private static SqliteConnection OpenIndex(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using (new FileStream(full, FileMode.CreateNew, FileAccess.Write)) { }
            var created = ExplorerData.Open(full, true);
            try
            {
                Execute(created, "PRAGMA application_id=1179404115; CREATE TABLE sources(id INTEGER PRIMARY KEY,side TEXT NOT NULL,version TEXT NOT NULL,path TEXT NOT NULL,hash TEXT NOT NULL,name TEXT NOT NULL,rows INTEGER NOT NULL,columns_json TEXT NOT NULL,encoding TEXT NOT NULL,UNIQUE(side,version,path,hash,encoding));");
                return created;
            }
            catch { created.Dispose(); throw; }
        }
        // Verify ownership using a read-only connection BEFORE opening for writes.
        using (var read = ExplorerData.Open(full))
        using (var q = read.CreateCommand())
        {
            q.CommandText = "PRAGMA application_id";
            if (Convert.ToInt64(q.ExecuteScalar(), CultureInfo.InvariantCulture) != 1179404115)
                throw new InvalidDataException("Le fichier choisi n'est pas un index GM Studio.");
        }
        return ExplorerData.Open(full, true);
    }
    private static SourceInfo ReadSource(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1),
        r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetString(7), r.GetString(8));

    public static IReadOnlyList<TableRef> Tables(string index)
    {
        if (!File.Exists(index)) return [];
        using var c = ExplorerData.Open(index);
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id,side,version,path,hash,name,rows,columns_json,encoding FROM sources ORDER BY name,side,version,id";
        using var r = q.ExecuteReader();
        var result = new List<TableRef>();
        while (r.Read())
        {
            var s = ReadSource(r);
            result.Add(new(index, "data_" + s.Id, $"{s.Name} | {s.Side} | {s.Version} | #{s.Id}",
                true, $"{s.Path} | SHA256 {s.Hash} | {s.Encoding} | {s.Rows} lignes"));
        }
        return result;
    }
    internal static SourceInfo Find(string index, string tableName)
    {
        using var c = ExplorerData.Open(index);
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id,side,version,path,hash,name,rows,columns_json,encoding FROM sources WHERE 'data_' || id = $name";
        q.Parameters.AddWithValue("$name", tableName);
        using var r = q.ExecuteReader();
        if (!r.Read()) throw new InvalidDataException("Source indexée absente.");
        return ReadSource(r);
    }
    public static ImportResult Import(string index, string file, string side, string version, Encoding? encoding = null)
    {
        if (side is not ("Client" or "Serveur" or "Non précisé")) throw new ArgumentException("Côté invalide.");
        if (string.IsNullOrWhiteSpace(version)) throw new ArgumentException("Version obligatoire.");
        file = Path.GetFullPath(file);
        if (Path.GetFullPath(index).Equals(file, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Index et source identiques.");
        try
        {
            var t = ShnReader.ReadFile(file);
            string enc = encoding?.WebName ?? "historique-cp1252";
            var metadata = JsonSerializer.Serialize(t.Columns.Select(x => new ColumnInfo(x.Position, x.Name, x.TypeCode, x.Width, x.Interpretation)));
            using var c = OpenIndex(index);
            using var tx = c.BeginTransaction();
            using var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO sources(side,version,path,hash,name,rows,columns_json,encoding) VALUES($side,$version,$path,$hash,$name,$rows,$cols,$enc) ON CONFLICT(side,version,path,hash,encoding) DO NOTHING";
            insert.Parameters.AddWithValue("$side", side); insert.Parameters.AddWithValue("$version", version);
            insert.Parameters.AddWithValue("$path", file); insert.Parameters.AddWithValue("$hash", t.Sha256);
            insert.Parameters.AddWithValue("$name", Path.GetFileNameWithoutExtension(file));
            insert.Parameters.AddWithValue("$rows", t.Rows.Count); insert.Parameters.AddWithValue("$cols", metadata);
            insert.Parameters.AddWithValue("$enc", enc);
            if (insert.ExecuteNonQuery() == 0) { tx.Rollback(); return new(file, true, true, "Déjà indexé"); }
            using var idQuery = c.CreateCommand();
            idQuery.Transaction = tx;
            idQuery.CommandText = "SELECT last_insert_rowid()";
            long id = Convert.ToInt64(idQuery.ExecuteScalar(), CultureInfo.InvariantCulture);
            string name = "data_" + id;
            var colNames = t.Columns.Select(col => "c" + col.Position).ToArray();
            Execute(c, "CREATE TABLE " + name + "(Ligne INTEGER PRIMARY KEY" +
                string.Concat(colNames.Select(n => "," + n)) + ")", tx);
            using var row = c.CreateCommand();
            row.Transaction = tx;
            var pars = Enumerable.Range(0, colNames.Length + 1).Select(i => "$p" + i).ToArray();
            row.CommandText = "INSERT INTO " + name + " VALUES(" + string.Join(",", pars) + ")";
            foreach (var p in pars) row.Parameters.AddWithValue(p, DBNull.Value);
            foreach (var item in t.Rows)
            {
                row.Parameters[0].Value = item.Position;
                for (int i = 0; i < item.Cells.Count; i++)
                {
                    var value = item.Cells[i].Value(encoding);
                    row.Parameters[i + 1].Value = value switch
                    {
                        float f when !float.IsFinite(f) => f.ToString(CultureInfo.InvariantCulture),
                        uint u => (long)u, ushort u => (long)u, byte b => (long)b,
                        _ => value
                    };
                }
                row.ExecuteNonQuery();
            }
            foreach (var col in t.Columns.Where(x => new[] { "ID", "InxName", "Name" }.Contains(x.Name, StringComparer.OrdinalIgnoreCase)))
                Execute(c, $"CREATE INDEX ix_{id}_{col.Position} ON {name}(c{col.Position} COLLATE NOCASE)", tx);
            tx.Commit();
            int unknown = t.Columns.Count(x => x.Interpretation == "raw-unverified");
            return new(file, true, false, $"{t.Rows.Count} lignes; {unknown} colonne(s) brute(s) non interprétée(s)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or DecoderFallbackException or InvalidOperationException or InvalidDataException)
        {
            return new(file, false, false, ex.Message);
        }
    }

    public static IEnumerable<string> Discover(string directory) =>
        Directory.EnumerateFiles(directory, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
        }).Where(x => Path.GetExtension(x).Equals(".shn", StringComparison.OrdinalIgnoreCase));
}
