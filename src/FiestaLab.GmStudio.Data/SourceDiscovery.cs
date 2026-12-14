namespace FiestaLab.GmStudio.Data;

public sealed record ResourceFolder(string Path, string Kind, int Count);
public sealed record SourceScan(string Root, IReadOnlyList<string> ShnFiles,
    IReadOnlyList<string> AtlasFolders, IReadOnlyList<ResourceFolder> Folders, IReadOnlyList<string> Warnings);

public static class SourceDiscovery
{
    private static readonly HashSet<string> NamedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shine", "9Data", "ressystem", "Icon", "resmap", "resmenu", "reschar", "resitem",
        "resmob", "resmonster", "resnpc", "reseffect", "resworld", "resobject", "save", "combat-v2"
    };
    private static readonly HashSet<string> ArtExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".nif", ".kf", ".kfm", ".tga", ".png", ".bmp", ".jpg", ".dds"
    };
    private static string Canonical(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static bool Inside(string parent, string child)
    {
        string relative = Path.GetRelativePath(parent, child);
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }
    public static void ValidateRoots(string? client, string? server)
    {
        foreach (var root in new[] {client,server})
            if (!string.IsNullOrWhiteSpace(root))
            {
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Choisir le dossier réel, pas une jonction : " + root);
            }
        if (!string.IsNullOrWhiteSpace(client) && !string.IsNullOrWhiteSpace(server) &&
            (Inside(Canonical(client), Canonical(server)) || Inside(Canonical(server), Canonical(client))))
            throw new ArgumentException("Les racines client et serveur doivent être distinctes et non imbriquées.");
    }
    public static SourceScan Scan(string root)
    {
        ValidateRoots(root, null);
        root = Canonical(root);
        var shn = new List<string>();
        var atlases = new List<string>();
        var folders = new List<ResourceFolder>();
        var warnings = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out string? dir))
        {
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                { warnings.Add("Jonction/lien ignoré : " + dir); continue; }
                int shnCount = 0, ddsCount = 0, artCount = 0;
                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    { warnings.Add("Lien fichier ignoré : " + file); continue; }
                    string ext = Path.GetExtension(file);
                    if (ext.Equals(".shn", StringComparison.OrdinalIgnoreCase)) { shn.Add(file); shnCount++; }
                    if (ext.Equals(".dds", StringComparison.OrdinalIgnoreCase)) ddsCount++;
                    if (ArtExtensions.Contains(ext)) artCount++;
                }
                if (shnCount > 0) folders.Add(new(dir,"SHN",shnCount));
                if (ddsCount > 0) { folders.Add(new(dir,"DDS",ddsCount)); atlases.Add(dir); }
                if (artCount > ddsCount) folders.Add(new(dir,"Autres ressources graphiques",artCount-ddsCount));
                if (NamedFolders.Contains(Path.GetFileName(dir))) folders.Add(new(dir,"Dossier reconnu",0));
                if (File.Exists(Path.Combine(dir,"character-roster-v1.json")) && Directory.Exists(Path.Combine(dir,"combat-v2")))
                    folders.Add(new(dir,"Sauvegardes émulateur détectées (non lues)",0));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { warnings.Add(dir + " : " + ex.Message); }
            try
            {
                foreach (string child in Directory.EnumerateDirectories(dir))
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Push(child);
                    else warnings.Add("Jonction/lien ignoré : " + child);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { warnings.Add(dir + " : " + ex.Message); }
        }
        shn.Sort(StringComparer.OrdinalIgnoreCase);
        atlases.Sort(StringComparer.OrdinalIgnoreCase);
        folders.Sort((a,b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path,b.Path));
        return new(root,shn,atlases,folders,warnings);
    }

    public static string ResolveAtlas(string file, IEnumerable<string> folders, string? manual = null)
    {
        if (string.IsNullOrEmpty(file) || file.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-'))
            throw new InvalidDataException("Nom d'atlas invalide.");
        string name = file + ".dds";
        string[] Matches(IEnumerable<string> dirs) => dirs.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(d => Directory.EnumerateFiles(d).Where(f => Path.GetFileName(f).Equals(name,StringComparison.OrdinalIgnoreCase)))
            .Where(f => (File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // An explicitly selected manual folder wins; otherwise refuse ambiguity.
        var candidates = manual is not null ? Matches([manual]) : [];
        if (candidates.Length == 0) candidates = Matches(folders);
        if (candidates.Length == 0) throw new FileNotFoundException("Atlas non trouvé : " + name);
        if (candidates.Length != 1) throw new InvalidDataException("Plusieurs atlas " + name + " ; préciser Dossier Icon (manuel).");
        return candidates[0];
    }
}
