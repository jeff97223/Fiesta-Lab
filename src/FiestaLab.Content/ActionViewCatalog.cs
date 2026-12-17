using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

/// <summary>Original action IDs and their native view type, not a named emote allowlist.</summary>
public sealed class ActionViewCatalog
{
    private readonly Dictionary<byte,int> types = new();
    public IEnumerable<byte> EmoteIds => types.Where(row => row.Value == 1).Select(row => row.Key);
    public bool CanStart(byte id) => types.TryGetValue(id,out int type) && type != 2;
    public bool Contains(byte id) => types.ContainsKey(id);

    public static async Task<ActionViewCatalog?> LoadIfPresentAsync(string directory)
    {
        string path = Path.Combine(directory,"ActionViewInfo.shn");
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 1024*1024) throw new InvalidDataException("Action view table too large");
        var parser = new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        var table = (await parser.ReadAsync(path)).Single();
        var result = new ActionViewCatalog();
        foreach (var row in table.Rows)
        {
            if (!row.TryGetValue("nIndex",out var index) || index is null ||
                !row.TryGetValue("eActionType",out var type) || type is null)
                throw new InvalidDataException("Incomplete native action view row");
            // Shine scans the rows in order and uses the first match.
            result.types.TryAdd(Convert.ToByte(index),Convert.ToInt32(type));
        }
        return result;
    }
}
