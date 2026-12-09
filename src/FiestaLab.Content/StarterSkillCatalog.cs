using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

public sealed record StarterSkillSet(IReadOnlyList<ushort> Active, IReadOnlyList<ushort> Passive);

// Classify known starter IDs using the reviewed reference tables, not guessed ID ranges.
public sealed class StarterSkillCatalog
{
    private readonly HashSet<ushort> active;
    private readonly HashSet<ushort> passive;
    private readonly HashSet<ushort> ambiguous;
    public IReadOnlyList<ushort> AmbiguousIds => ambiguous.Order().ToArray();
    private StarterSkillCatalog(HashSet<ushort> active, HashSet<ushort> passive, HashSet<ushort> ambiguous)
    {
        this.active = active;
        this.passive = passive;
        this.ambiguous = ambiguous;
    }

    public static async Task<StarterSkillCatalog> LoadAsync(string activePath, string passivePath)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        var ambiguous = new HashSet<ushort>();
        async Task<HashSet<ushort>> Read(string path, string name)
        {
            if (new FileInfo(path).Length > 16 * 1024 * 1024 || !parser.CanHandle(path))
                throw new InvalidDataException("Unexpected skill table");
            var tables = await parser.ReadAsync(path);
            if (tables.Count != 1 || tables[0].Schema.TableName != name ||
                tables[0].Schema.SourceFormat != "shn")
                throw new InvalidDataException("Wrong skill table");
            var ids = new HashSet<ushort>();
            foreach (var row in tables[0].Rows)
            {
                int id = MobCatalog.Number(row, "ID");
                if (id < 0 || id >= ushort.MaxValue)
                    throw new InvalidDataException("Invalid skill definition");
                if (!ids.Add((ushort)id)) ambiguous.Add((ushort)id);
            }
            return ids;
        }
        return new StarterSkillCatalog(await Read(activePath, "ActiveSkill"),
            await Read(passivePath, "PassiveSkill"), ambiguous);
    }

    public StarterSkillSet Classify(CharacterStarterKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        if (!kit.IsValid()) throw new InvalidDataException("Invalid starter kit");
        return Classify(kit.SkillIds);
    }

    public StarterSkillSet Classify(IReadOnlyList<ushort> learned)
    {
        ArgumentNullException.ThrowIfNull(learned);
        var a = new List<ushort>();
        var p = new List<ushort>();
        foreach (ushort id in learned)
        {
            bool isActive = active.Contains(id), isPassive = passive.Contains(id);
            if (ambiguous.Contains(id) || isActive == isPassive)
                throw new InvalidDataException($"Missing or ambiguous starter skill {id}");
            if (isActive) a.Add(id);
            else p.Add(id);
        }
        return new StarterSkillSet(a.AsReadOnly(), p.AsReadOnly());
    }
}
