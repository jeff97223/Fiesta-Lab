using Fiesta.Collab.Core.Models;

namespace FiestaLab.Content;

// The ten unsigned WORDs of the native MobResist record (Zone.h 1339615).
// The player DispelIndex/grade selector is intentionally not used for mobs.
public readonly record struct MobResistanceProfile(ushort Dot, ushort Stun, ushort MoveSpeed,
    ushort Fear, ushort Binding, ushort Reverse, ushort Mesmerize, ushort SeverBone,
    ushort KnockBack, ushort TbMinus)
{
    // Zone.c 17471–17519: selector depends solely on SubDispelIndex.
    public int ForSubDispelIndex(int index) => index switch
    {
        1 => Stun, 2 => MoveSpeed, 3 => Fear, 4 => Dot,
        7 => Reverse, 8 => Binding, 9 => Mesmerize,
        10 => SeverBone, 11 => KnockBack, 12 => TbMinus,
        _ => 0
    };
}

public sealed class MobResistanceCatalog
{
    private readonly Dictionary<string, MobResistanceProfile> profiles;
    private MobResistanceCatalog(Dictionary<string, MobResistanceProfile> profiles) => this.profiles = profiles;
    public int Count => profiles.Count;

    // Zone.c 470912 and 473597: exact, case-sensitive named lookup.
    public MobResistanceProfile Resolve(string index)
    {
        ArgumentException.ThrowIfNullOrEmpty(index);
        if (index.StartsWith("-", StringComparison.Ordinal)) return default;
        return profiles.TryGetValue(index, out var profile)
            ? profile : throw new InvalidDataException("Unknown mob resistance index: " + index);
    }

    public static MobResistanceCatalog FromTable(TableEntry table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.Schema.TableName != "MobResist" || table.Schema.SourceFormat != "shn")
            throw new InvalidDataException("Unexpected MobResist table identity");
        var profiles = new Dictionary<string, MobResistanceProfile>(StringComparer.Ordinal);
        foreach (var row in table.Rows)
        {
            if (!row.TryGetValue("InxName", out var value) || value is not string name ||
                string.IsNullOrWhiteSpace(name) || name.StartsWith("-", StringComparison.Ordinal))
                throw new InvalidDataException("Invalid MobResist InxName");
            ushort Word(string key)
            {
                int n = MobCatalog.Number(row, key);
                if (n is < 0 or > ushort.MaxValue) throw new InvalidDataException("Invalid MobResist " + key);
                return (ushort)n;
            }
            var profile = new MobResistanceProfile(Word("ResDot"), Word("ResStun"), Word("ResMoveSpeed"),
                Word("ResFear"), Word("ResBinding"), Word("ResReverse"), Word("ResMesmerize"),
                Word("ResSeverBone"), Word("ResKnockBack"), Word("ResTBMinus"));
            if (!profiles.TryAdd(name, profile)) throw new InvalidDataException("Duplicate MobResist index: " + name);
        }
        if (profiles.Count == 0) throw new InvalidDataException("Empty MobResist table");
        return new MobResistanceCatalog(profiles);
    }
}
