using System.Data;
using System.Globalization;
using System.Text.Json;

namespace FiestaLab.GmStudio.Data;

public sealed record WorkspaceSettings(string? Catalogue = null, string? IconFolder = null,
    string? ImportFolder = null, string Side = "Non précisé", string Version = "NA2016", int EncodingIndex = 0,
    string? ClientRoot = null, string? ServerRoot = null, string[]? AtlasFolders = null)
{
    public static WorkspaceSettings Load(string path)
    {
        if (!File.Exists(path)) return new();
        return JsonSerializer.Deserialize<WorkspaceSettings>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Préférences GM Studio invalides.");
    }

    public void Save(string path)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                JsonSerializer.Serialize(stream, this);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

// Bounded navigation snapshots; no persistence of game records.
public sealed class ViewHistory<T>(int maxEntries, long maxWeight)
{
    private readonly LinkedList<(T Value, long Weight)> entries = new();
    private long weight;
    public int Count => entries.Count;
    public bool Push(T value, long size)
    {
        if (size < 0 || size > maxWeight || maxEntries < 1) return false;
        while (entries.Count > 0 && (entries.Count >= maxEntries || size > maxWeight - weight))
        {
            weight -= entries.First!.Value.Weight;
            entries.RemoveFirst();
        }
        entries.AddLast((value, size)); weight += size;
        return true;
    }
    public bool TryPop(out T value)
    {
        if (entries.Last is not { } last) { value = default!; return false; }
        value = last.Value.Value; weight -= last.Value.Weight; entries.RemoveLast(); return true;
    }
    public void Clear() { entries.Clear(); weight = 0; }
}

public static class GmCommands
{
    // Contract: ZoneLaboratoryCommands.TryHandle and
    // WorldSessions.Session.LaboratoryItemRejection / LaboratoryLinkRejection.
    // These construct text only; they do not confer permission or execute it.
    private static bool Token(string? value) => !string.IsNullOrEmpty(value) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    private static bool UInt16(string? value, out ushort n) =>
        ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out n);
    public static string MakeItem(DataRow item, int count, bool byId)
    {
        if (!UInt16(RelatedRecords.Field(item, "ID"), out ushort id))
            throw new ArgumentException("ID objet absent ou hors limites.");
        if (!int.TryParse(RelatedRecords.Field(item, "MaxLot"), NumberStyles.None, CultureInfo.InvariantCulture, out int max) ||
            max <= 0 || count <= 0 || count > max)
            throw new ArgumentException("Quantité hors MaxLot ou MaxLot absent.");
        string? inx = RelatedRecords.Field(item, "InxName");
        if (!byId && (!Token(inx) || UInt16(inx, out _)))
            throw new ArgumentException("InxName incompatible avec le parseur ; utiliser l'ID.");
        return FormattableString.Invariant($"&makeitem {(byId ? id.ToString(CultureInfo.InvariantCulture) : inx)} {count}");
    }
    public static string LinkTo(string mapName, int x, int y)
    {
        if (!Token(mapName)) throw new ArgumentException("Nom interne de carte absent ou invalide.");
        if (x is < 0 or > 1_000_000 || y is < 0 or > 1_000_000)
            throw new ArgumentException("Coordonnées hors limites du serveur.");
        return FormattableString.Invariant($"&linkto {mapName} {x} {y}");
    }
}
