using System.Globalization;

namespace FiestaLab.Content;

public readonly record struct CharacterExperienceBand(byte Level, long PreviousExperience, long NextExperience);

// Original cumulative XP thresholds. Read-only data; no level-up, stat or class evolution
// policy is inferred here. All rows are retained, independently of the configured cap.
public sealed class CharacterExperienceCatalog
{
    private readonly CharacterExperienceBand[] bands;
    public byte ConfiguredLevelLimit { get; }
    public int Count => bands.Length;

    private CharacterExperienceCatalog(byte limit, CharacterExperienceBand[] bands)
    {
        ConfiguredLevelLimit = limit;
        this.bands = bands;
    }

    public static CharacterExperienceCatalog Load(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024)
            throw new InvalidDataException("Character experience table too large");
        return Parse(File.ReadAllText(path));
    }

    public static CharacterExperienceCatalog Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 1024 * 1024) throw new InvalidDataException("Character experience table too large");
        var rows = new SortedDictionary<byte, long>();
        byte limit = 0;
        string table = "";
        bool schema = false;
        using var reader = new StringReader(text);
        while (reader.ReadLine() is string line)
        {
            var fields = line.Split(';', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0) continue;
            if (fields[0] == "#table")
            {
                if (fields.Length != 2) throw new InvalidDataException("Invalid table name");
                table = fields[1];
                continue;
            }
            if (table == "Common" && fields[0] == "#record" && fields.Length > 1 && fields[1] == "LevelLimit")
            {
                if (limit != 0 || fields.Length != 3 ||
                    !byte.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit == 0)
                    throw new InvalidDataException("Invalid configured level limit");
            }
            if (table != "StatTable") continue;
            if (fields[0] == "#columnname")
            {
                if (schema || fields.Length < 3 || fields[1] != "level" || fields[2] != "NextExp")
                    throw new InvalidDataException("Unexpected experience table schema");
                schema = true;
            }
            if (fields[0] != "#record") continue;
            if (!schema || fields.Length < 3 ||
                !byte.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out byte level) ||
                !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long next) ||
                level == 0 || next <= 0 || !rows.TryAdd(level, next))
                throw new InvalidDataException("Invalid or duplicate experience row");
        }
        if (!schema || limit == 0 || rows.Count < limit)
            throw new InvalidDataException("Incomplete character experience table");
        var bands = new List<CharacterExperienceBand>(rows.Count);
        long prev = 0;
        foreach (var row in rows)
        {
            if (row.Key != bands.Count + 1 || row.Value <= prev)
                throw new InvalidDataException("Experience levels must be contiguous and cumulative thresholds increasing");
            bands.Add(new(row.Key, prev, row.Value));
            prev = row.Value;
        }
        return new(limit, bands.ToArray());
    }

    public CharacterExperienceBand At(int level) =>
        level >= 1 && level <= bands.Length ? bands[level - 1] :
        throw new ArgumentOutOfRangeException(nameof(level));

    // The caller chooses the supported level ceiling. This derives the display band
    // without mutating XP, capping rewards or triggering a class promotion.
    public CharacterExperienceBand Resolve(long totalExperience, int levelCeiling)
    {
        if (totalExperience < 0) throw new ArgumentOutOfRangeException(nameof(totalExperience));
        _ = At(levelCeiling);
        int lo = 1, hi = levelCeiling;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (totalExperience >= At(mid).NextExperience) lo = mid + 1;
            else hi = mid;
        }
        return At(lo);
    }
}
