using System.Globalization;
using System.Text.RegularExpressions;

namespace FiestaLab.Content;

public sealed record CharacterStart(byte Class, string Map, int X, int Y, int Hp, int Sp,
    int HpStones, int SpStones, long Money, ushort Level, long Experience);
public sealed record StarterItem(byte Class, ushort ItemId, int Lot);
public sealed record StarterSkill(byte Class, ushort SkillId);
public sealed record StarterShape(byte Class, int FaceMax, int HairMax, int ColorMax);
public sealed record StarterShortcut(byte Class, int Slot, int Code, int Value);

// Narrow parser for the reviewed NA2016 DefaultCharacterData.txt syntax.
// Data remains external; do not hardcode a replacement table.
public sealed class CharacterCreationCatalog
{
    private readonly Dictionary<byte, CharacterStart> starts = new();
    public IReadOnlyCollection<CharacterStart> Starts => starts.Values;
    public IReadOnlyList<StarterItem> Items { get; private set; } = Array.Empty<StarterItem>();
    public IReadOnlyList<StarterSkill> Skills { get; private set; } = Array.Empty<StarterSkill>();
    public IReadOnlyList<StarterShape> Shapes { get; private set; } = Array.Empty<StarterShape>();
    public IReadOnlyList<StarterShortcut> Shortcuts { get; private set; } = Array.Empty<StarterShortcut>();
    private CharacterCreationCatalog() { }

    public CharacterStart? Find(byte characterClass) => starts.GetValueOrDefault(characterClass);

    public static CharacterCreationCatalog Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 1024 * 1024) throw new InvalidDataException("Character defaults too large");
        var result = new CharacterCreationCatalog();
        var items = new List<StarterItem>();
        var skills = new List<StarterSkill>();
        var shapes = new List<StarterShape>();
        var shortcuts = new List<StarterShortcut>();
        using var reader = new StringReader(text);
        bool inDefinition = false, ended = false;
        int lineNo = 0;
        while (reader.ReadLine() is string line)
        {
            lineNo++;
            line = line.Split(';', 2)[0].Trim();
            if (line.Length == 0) continue;
            try
            {
                if (ended) throw new InvalidDataException("Data after end marker");
                if (line.StartsWith("#DEFINE ", StringComparison.Ordinal) ||
                    line.StartsWith("#DEFINE\t", StringComparison.Ordinal))
                {
                    if (inDefinition) throw new InvalidDataException("Nested definition");
                    inDefinition = true;
                    continue;
                }
                if (line == "#ENDDEFINE")
                {
                    if (!inDefinition) throw new InvalidDataException("Unexpected end of definition");
                    inDefinition = false;
                    continue;
                }
                if (inDefinition)
                {
                    if (line is not ("<INTEGER>" or "<STRING>"))
                        throw new InvalidDataException("Unexpected definition type");
                    continue;
                }
                if (line == "#END") { ended = true; continue; }

                var v = Regex.Split(line, @"[\s,]+").Where(s => s.Length > 0).ToArray();
                var cls = byte.Parse(v[1], NumberStyles.None, CultureInfo.InvariantCulture);
                if (cls is 0 or > 31) throw new InvalidDataException("Invalid class");
                switch (v[0])
                {
                    case "CHARACTER" when v.Length == 12:
                        string map = Unquote(v[2]);
                        if (map.Length is < 1 or > 11 || !map.All(char.IsAsciiLetterOrDigit))
                            throw new InvalidDataException("Invalid map name");
                        var start = new CharacterStart(cls, map, N(v[3]), N(v[4]), N(v[5]), N(v[6]),
                            N(v[7]), N(v[8]), L(v[9]), U(v[10]), L(Unquote(v[11])));
                        if (start.Hp == 0 || start.Level == 0 || !result.starts.TryAdd(cls, start))
                            throw new InvalidDataException("Invalid or duplicate character start");
                        break;
                    case "ITEM" when v.Length == 4:
                        var item = new StarterItem(cls, U(v[2]), N(v[3]));
                        if (item.Lot == 0 || item.ItemId == ushort.MaxValue)
                            throw new InvalidDataException("Invalid starter item");
                        items.Add(item);
                        break;
                    case "SKILL" when v.Length == 3:
                        skills.Add(new StarterSkill(cls, U(v[2])));
                        break;
                    case "MAXSHAPE" when v.Length == 5:
                        shapes.Add(new StarterShape(cls, N(v[2]), N(v[3]), N(v[4])));
                        break;
                    case "SHORTCUT" when v.Length == 5:
                        shortcuts.Add(new StarterShortcut(cls, N(v[2]), N(v[3]), N(v[4])));
                        break;
                    default: throw new InvalidDataException("Unknown or malformed character default row");
                }
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or IndexOutOfRangeException or InvalidDataException)
            {
                throw new InvalidDataException($"Invalid character default at line {lineNo}", ex);
            }
        }
        if (!ended || inDefinition || result.starts.Count == 0 ||
            shapes.Select(s => s.Class).Distinct().Count() != shapes.Count ||
            shortcuts.Select(s => (s.Class, s.Slot)).Distinct().Count() != shortcuts.Count)
            throw new InvalidDataException("Incomplete or duplicate character defaults");
        result.Items = items.AsReadOnly();
        result.Skills = skills.AsReadOnly();
        result.Shapes = shapes.AsReadOnly();
        result.Shortcuts = shortcuts.AsReadOnly();
        return result;
    }

    private static int N(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
    private static long L(string value) => long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
    private static ushort U(string value) => ushort.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
    private static string Unquote(string value) =>
        value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] :
        throw new InvalidDataException("Expected quoted field");
}
