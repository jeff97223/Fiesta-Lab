using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// Load only reviewed reference SHN files. Missing tables fail closed.
public sealed class CharacterCreationPolicy
{
    private readonly HashSet<byte> hair, colors, faces;
    private readonly (string Name, int Type)[] blocked;
    private CharacterCreationPolicy(HashSet<byte> hair, HashSet<byte> colors, HashSet<byte> faces,
        (string Name, int Type)[] blocked)
    {
        this.hair=hair; this.colors=colors; this.faces=faces; this.blocked=blocked;
    }

    public IReadOnlyList<byte> FreeHair => hair.Order().ToArray();
    public IReadOnlyList<byte> FreeColors => colors.Order().ToArray();
    public IReadOnlyList<byte> FreeFaces => faces.Order().ToArray();

    public bool AllowsName(string name)
    {
        if (name is not { Length: >=1 and <=16 } || !name.All(char.IsAsciiLetterOrDigit)) return false;
        string upper=name.ToUpperInvariant();
        return !blocked.Any(b=>b.Type==0
            ? string.Equals(upper,b.Name.ToUpperInvariant(),StringComparison.Ordinal)
            : upper.Contains(b.Name,StringComparison.Ordinal));
    }

    public bool AllowsAppearance(CharacterAppearance appearance) =>
        appearance.IsValid() && hair.Contains(appearance.Hair) &&
        colors.Contains(appearance.HairColor) && faces.Contains(appearance.Face);

    public static async Task<CharacterCreationPolicy> LoadAsync(string directory)
    {
        var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        async Task<TableEntry> Read(string name)
        {
            string path=Path.Combine(directory,name+".shn");
            if (new FileInfo(path).Length is <=36 or >1048576 || !parser.CanHandle(path))
                throw new InvalidDataException("Invalid creation table envelope");
            var tables=await parser.ReadAsync(path);
            if (tables.Count!=1 || tables[0].Schema.TableName!=name || tables[0].Schema.SourceFormat!="shn")
                throw new InvalidDataException("Unexpected creation table");
            return tables[0];
        }
        async Task<HashSet<byte>> Free(string name)
        {
            var rows=(await Read(name)).Rows;
            // Do not approve ambiguous IDs with any non-free definition.
            var result=rows.GroupBy(r=>MobCatalog.Number(r,"ID"))
                .Where(g=>g.Key is >=0 and <=255 && g.All(r=>MobCatalog.Number(r,"Grade")==0))
                .Select(g=>(byte)g.Key).ToHashSet();
            if (result.Count==0) throw new InvalidDataException("No free appearances");
            return result;
        }
        var filters=new List<(string,int)>();
        foreach(var row in (await Read("BadNameFilter")).Rows)
        {
            int type=MobCatalog.Number(row,"Type");
            if (!row.TryGetValue("BadName",out var value) || value is not string word)
                throw new InvalidDataException("Invalid name filter");
            if (word.Length>0 && type is 0 or 1) filters.Add((word,type));
        }
        if (filters.Count==0) throw new InvalidDataException("Empty supported name filter");
        return new CharacterCreationPolicy(await Free("HairInfo"),await Free("HairColorInfo"),
            await Free("FaceInfo"),filters.ToArray());
    }
}
