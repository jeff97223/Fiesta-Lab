using System.Globalization;
using Fiesta.Emu.Zone.Data;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// The original per-class, per-level BASE values, not the derived combat formula.
// Native PointSoulStone: soul, maxsoul, buysoul, three u32 fields.
public sealed record SoulStoneDefinition(int Recovery,int Capacity,int UnitPrice)
{
    public bool IsValid => Recovery>=0 && Capacity is >=0 and <=ushort.MaxValue && UnitPrice>=0;
}

public sealed record CharacterClassStats(byte Level, int Strength, int Constitution, int Dexterity,
    int Intelligence, int Wisdom, int MentalPower, int MaxHp, int MaxSp, int SkillPowerPoints)
{
    public SoulStoneDefinition? HpStone { get; init; }
    public SoulStoneDefinition? SpStone { get; init; }
}

public sealed class CharacterClassCatalog
{
    private readonly Dictionary<byte, IReadOnlyDictionary<byte, CharacterClassStats>> tables;
    public int Count => tables.Count;
    public IReadOnlyList<byte> MissingClassIds { get; }

    private CharacterClassCatalog(Dictionary<byte, IReadOnlyDictionary<byte, CharacterClassStats>> tables,
        IReadOnlyList<byte> missing)
    {
        this.tables = tables;
        MissingClassIds = missing;
    }

    public CharacterClassStats? Find(byte classId, byte level) =>
        tables.TryGetValue(classId, out var table) ? table.GetValueOrDefault(level) : null;

    // Use the class name/ID relationship from the actual SHN, not a second hand-written class list.
    public static async Task<CharacterClassCatalog> LoadAsync(string directory)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        string namePath = Path.Combine(directory, "ClassName.shn");
        if (new FileInfo(namePath).Length is <= 36 or > 16 * 1024 * 1024 || !parser.CanHandle(namePath))
            throw new InvalidDataException("Invalid class name table envelope");
        var names = await parser.ReadAsync(namePath);
        if (names.Count != 1 || names[0].Schema.TableName != "ClassName")
            throw new InvalidDataException("Invalid class name table");
        var files = Directory.EnumerateFiles(Path.Combine(directory, "World"), "Param*Server.txt")
            .ToDictionary(p => Path.GetFileName(p)!, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<byte, IReadOnlyDictionary<byte, CharacterClassStats>>();
        var seen = new HashSet<byte>();
        var missing = new List<byte>();
        foreach (var row in names[0].Rows)
        {
            int id = MobCatalog.Number(row, "ClassID");
            if (id == 0) continue;
            if (id is < 1 or > byte.MaxValue || !seen.Add((byte)id))
                throw new InvalidDataException("Invalid or duplicate class ID");
            if (!row.TryGetValue("acEngName", out var value) || value is not string name ||
                !files.TryGetValue("Param" + name.Trim() + "Server.txt", out string? path))
            {
                missing.Add((byte)id);
                continue;
            }
            result.Add((byte)id, LoadTable(path));
        }
        return new(result, missing.AsReadOnly());
    }

    public static IReadOnlyDictionary<byte, CharacterClassStats> LoadTable(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024)
            throw new InvalidDataException("Class parameter table too large");
        var tables = ShineTable.ParseFile(path).Where(t => t.Name.Equals("Param", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (tables.Length != 1 || tables[0].Rows.Count == 0)
            throw new InvalidDataException("Missing class parameter table");
        var table = tables[0];
        int N(IReadOnlyList<string> row, string column)
        {
            if (!int.TryParse(table.Get(row, column), NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                throw new InvalidDataException("Invalid class parameter: " + column);
            return n;
        }
        string[] stoneColumns=["SoulHP","MAXSoulHP","PriceHPStone","SoulSP","MAXSoulSP","PriceSPStone"];
        bool hasStones=stoneColumns.All(c=>table.Columns.Contains(c,StringComparer.OrdinalIgnoreCase));
        if(!hasStones && stoneColumns.Any(c=>table.Columns.Contains(c,StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("Incomplete soulstone class parameters");
        var result = new Dictionary<byte, CharacterClassStats>();
        foreach (var row in table.Rows)
        {
            int level = N(row, "Level");
            if (level is < 1 or > byte.MaxValue)
                throw new InvalidDataException("Invalid class parameter level");
            var stats = new CharacterClassStats((byte)level, N(row, "Strength"), N(row, "Constitution"),
                N(row, "Dexterity"), N(row, "Intelligence"), N(row, "Wizdom"), N(row, "MentalPower"),
                N(row, "MaxHP"), N(row, "MaxSP"), N(row, "SkillPwrPt"));
            if(hasStones)
            {
                stats=stats with {
                    HpStone=new(N(row,"SoulHP"),N(row,"MAXSoulHP"),N(row,"PriceHPStone")),
                    SpStone=new(N(row,"SoulSP"),N(row,"MAXSoulSP"),N(row,"PriceSPStone"))
                };
                if(stats.HpStone is not {IsValid:true} || stats.SpStone is not {IsValid:true})
                    throw new InvalidDataException("Invalid native soulstone parameters");
            }
            if (stats.MaxHp <= 0 || !result.TryAdd(stats.Level, stats))
                throw new InvalidDataException("Invalid or duplicate class parameter row");
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<byte, CharacterClassStats>(result);
    }
}
