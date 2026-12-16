using FiestaLab.Core;
using FiestaLab.EmuZone;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// Original adapter to IkaronClaude's pinned Apache-2.0 libraries.
// Only these selected NA2016-style column names are supported; no inference or silent defaults.
public readonly record struct MobKillPermission(bool Cheat,bool Mob,bool User);

// Zone.c mdb_CanIKill uses the ordinal record index, not a name lookup.
// An absent/out-of-range row is the native all-zero default permission.
public sealed class MobKillPermissionCatalog
{
    private readonly MobKillPermission[] rows;
    private MobKillPermissionCatalog(MobKillPermission[] rows)=>this.rows=rows;
    public int Count=>rows.Length;
    public MobKillPermission Resolve(int index)=>index>=0&&index<=2&&index<rows.Length?rows[index]:default;
    public static MobKillPermissionCatalog FromTable(TableEntry table)
    {
        if(table.Schema.TableName!="MobKillAble"||table.Schema.SourceFormat!="shn"||table.Rows.Count>3)
            throw new InvalidDataException("Invalid MobKillAble table");
        var rows=table.Rows.Select((r,index)=>
        {
            if(MobCatalog.Number(r,"MobKillInx")!=index)
                throw new InvalidDataException("MobKillAble record order mismatch");
            bool Flag(string name)
            {
                int n=MobCatalog.Number(r,name);
                if(n is <0 or >255)throw new InvalidDataException("Invalid MobKillAble flag "+name);
                return n!=0;
            }
            return new MobKillPermission(Flag("Cheat"),Flag("Mob"),Flag("User"));
        }).ToArray();
        return new(rows);
    }
}
public sealed record MobDefinition(int Id, string Name, int Level, int MaxHp,
    int Constitution, int Armour, int Experience, bool Fightable)
{
    // Raw optional source columns; old synthetic fixtures may omit them. No speed conversion yet.
    public int? AbsoluteSize { get; init; }
    public int? PlayerSide { get; init; }
    public int? MobKillIndex { get; init; }
    // Null represents missing source data, never implicit permission.
    public MobKillPermission? KillPermission { get; init; }
    public int? WalkSpeed { get; init; }
    public int? RunSpeed { get; init; }
    public int? TurnSpeed { get; init; }
    // Original MobInfoServer fields; unknown remains distinct from ordinary wandering.
    public int? IsRoaming { get; init; }
    public int? RoamingNumber { get; init; }
    public int? RoamingDistance { get; init; }
    public int? RoamingRestTime { get; init; }
    public int? Strength { get; init; }
    public int? Dexterity { get; init; }
    public int? Intelligence { get; init; }
    public int? Evasion { get; init; }
    public int? MentalPower { get; init; }
    public int? MagicResistance { get; init; }
    // Null means the profile was not loaded, not a proven zero resistance.
    public string? ResistanceIndex { get; init; }
    public MobResistanceProfile? Resistance { get; init; }
    public int TypeCode { get; init; }
    public int DetectCode { get; init; }
    public MobTargetingProfile Targeting { get; init; }
    public MobPursuitProfile Pursuit { get; init; }
    public PhysicalDefenseProfile Defense => new(Level, Constitution, Armour) { Dexterity=Dexterity ?? 0, Evasion=Evasion ?? 0 };
}
public sealed class MobCatalog
{
    private readonly Dictionary<string, MobDefinition> byName;
    private MobCatalog(Dictionary<string, MobDefinition> definitions, MobResistanceCatalog? resistances)
    { byName = definitions; ResistanceProfiles = resistances; }
    public MobResistanceCatalog? ResistanceProfiles { get; }
    public int Count => byName.Count;
    public MobDefinition Get(string name) => byName.TryGetValue(name, out var value)
        ? value : throw new KeyNotFoundException("Unknown mob definition: " + name);

    // Trusted, reviewed files only. Upstream parser is not hardened against hostile input.
    public static async Task<MobCatalog> LoadAsync(string folder)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        async Task<TableEntry> Read(string filename)
        {
            string path = Path.Combine(folder, filename);
            var info = new FileInfo(path);
            if (info.Length > 16 * 1024 * 1024 || !parser.CanHandle(path))
                throw new InvalidDataException("Unexpected SHN envelope: " + filename);
            var tables = await parser.ReadAsync(path);
            if (tables.Count != 1) throw new InvalidDataException("Expected one table");
            return tables[0];
        }
        var infoTable = await Read("MobInfo.shn");
        var serverTable = await Read("MobInfoServer.shn");
        // Legacy fixture sets may omit this table. Keep that absence explicit.
        var resistances = File.Exists(Path.Combine(folder, "MobResist.shn"))
            ? MobResistanceCatalog.FromTable(await Read("MobResist.shn")) : null;
        var killPermissions = File.Exists(Path.Combine(folder,"MobKillAble.shn"))
            ?MobKillPermissionCatalog.FromTable(await Read("MobKillAble.shn")):null;
        return FromTables(infoTable, serverTable, resistances,killPermissions);
    }
    internal static int Number(Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v)) throw new InvalidDataException("Missing " + key);
        return v switch
        {
            byte n => n, sbyte n => n, ushort n => n, short n => n, int n => n,
            uint n when n <= int.MaxValue => (int)n,
            long n when n is >= int.MinValue and <= int.MaxValue => (int)n,
            ulong n when n <= int.MaxValue => (int)n,
            _ => throw new InvalidDataException("Invalid integer " + key)
        };
    }
    private static int? OptionalSpeed(Dictionary<string, object?> row, string key)
    {
        if (!row.ContainsKey(key)) return null;
        int n = Number(row, key);
        if (n < 0) throw new InvalidDataException("Negative " + key);
        return n;
    }
    private static string Name(Dictionary<string, object?> row) =>
        row.TryGetValue("InxName", out var v) && v is string s && !string.IsNullOrWhiteSpace(s)
            ? s : throw new InvalidDataException("Missing InxName");
    public static MobCatalog FromTables(TableEntry info, TableEntry server, MobResistanceCatalog? resistances = null,
        MobKillPermissionCatalog? killPermissions=null)
    {
        if (info.Schema.TableName != "MobInfo" || server.Schema.TableName != "MobInfoServer" ||
            info.Schema.SourceFormat != "shn" || server.Schema.SourceFormat != "shn")
            throw new InvalidDataException("Unexpected table identity");
        var serverById = new Dictionary<int, Dictionary<string, object?>>();
        foreach (var row in server.Rows)
        {
            int id = Number(row, "ID");
            if (id < 0 || !serverById.TryAdd(id, row)) throw new InvalidDataException("Duplicate or invalid server ID");
        }
        var names = new Dictionary<string, MobDefinition>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<int>();
        foreach (var row in info.Rows)
        {
            int id = Number(row, "ID");
            string name = Name(row);
            if (id < 0 || !seen.Add(id) || !serverById.TryGetValue(id, out var sr) ||
                !string.Equals(name, Name(sr), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Mob table join mismatch");
            int level = Number(row, "Level"), hp = Number(row, "MaxHP");
            int npc = Number(row, "IsNPC"), type = Number(row, "Type");
            int con = Number(sr, "Con"), ac = Number(sr, "AC"), xp = Number(sr, "MonEXP");
            // Upstream MobType values 0..5 are the six combat families. Conservative subset:
            // unknown, NPC, resource and object types are not spawned by this adapter.
            int detect = Number(sr, "EnemyDetectType");
            int range = Number(sr, "DetectCha"), cut = Number(sr, "CutInterval"), timeout = Number(sr, "CutNonAT");
            if (range < 0 || cut < 0 || timeout < 0) throw new InvalidDataException("Negative targeting parameter");
            int follow = Number(sr, "FollowCha"), walk = Number(sr, "WalkChase");
            int reset = Number(sr, "ResetInterval"), back = Number(sr, "Return2Regen");
            if (follow < 0 || walk < 0 || reset < 0 || back < 0)
                throw new InvalidDataException("Negative pursuit parameter");
            // Preserve unfamiliar type codes, but don't enable their combat without evidence.
            // Zero-level/zero-HP NoBrain objects are noncombat, even inside a known family.
            bool inertObject = level == 0 && hp == 0 && detect == 2;
            bool fightable = npc == 0 && type is >= 0 and <= 5 && !inertObject;
            if (npc is < 0 or > 1 || type < 0 || detect < 0 || level < 0 || hp < 0 || con < 0 || ac < 0 || xp < 0 ||
                (fightable && (level == 0 || hp == 0)))
                throw new InvalidDataException("Invalid mob fields");
            string? resIndex = null;
            if (sr.TryGetValue("ResIndex", out var rawIndex))
                resIndex = rawIndex is string index && !string.IsNullOrWhiteSpace(index)
                    ? index : throw new InvalidDataException("Invalid mob ResIndex: " + name);
            else if (resistances is not null)
                throw new InvalidDataException("Missing mob ResIndex: " + name);
            MobResistanceProfile? resistance = resIndex is null ? null :
                resIndex.StartsWith("-", StringComparison.Ordinal) ? new MobResistanceProfile() : resistances?.Resolve(resIndex);
            int? killIndex=sr.ContainsKey("MobKillInx")?Number(sr,"MobKillInx"):null;
            if(killPermissions is not null&&killIndex is null)
                throw new InvalidDataException("Missing MobKillInx: "+name);
            if (!names.TryAdd(name, new MobDefinition(id, name, level, hp, con, ac, xp, fightable)
                { ResistanceIndex = resIndex, Resistance = resistance, TypeCode = type, DetectCode = detect, Targeting = new(detect, range, cut, timeout), Pursuit = new(follow, walk, reset, back),
                  PlayerSide=OptionalSpeed(row,"IsPlayerSide"),MobKillIndex=killIndex,KillPermission=killIndex is int k?killPermissions?.Resolve(k):null,
                  AbsoluteSize = OptionalSpeed(row, "AbsoluteSize"),
                  WalkSpeed = OptionalSpeed(row, "WalkSpeed"), RunSpeed = OptionalSpeed(row, "RunSpeed"),
                  IsRoaming = OptionalSpeed(sr,"IsRoaming"), RoamingNumber = OptionalSpeed(sr,"RoamingNumber"),
                  RoamingDistance = OptionalSpeed(sr,"RoamingDistance"), RoamingRestTime = OptionalSpeed(sr,"RoamingRestTime"),
                  TurnSpeed = OptionalSpeed(sr, "TurnSpeed"), Strength = OptionalSpeed(sr, "Str"), Dexterity = OptionalSpeed(sr, "Dex"), Intelligence = OptionalSpeed(sr, "Int"), Evasion = OptionalSpeed(sr, "TB"), MentalPower = OptionalSpeed(sr, "Men"), MagicResistance = OptionalSpeed(sr, "MR") }))
                throw new InvalidDataException("Duplicate mob name");
        }
        if (names.Count == 0 || seen.Count != serverById.Count) throw new InvalidDataException("Unmatched mob tables");
        return new MobCatalog(names, resistances);
    }
}

// Single-owner prototype. Each instance handle is local to a map; immutable definitions are shared.
public sealed class CatalogWorld
{
    private readonly MobCatalog catalog;
    private readonly Dictionary<(int Map, int Handle), MobDefinition> instances = new();
    public WorldDirectory World { get; }
    public CatalogWorld(MobCatalog catalog, Func<int, PhysicalAttackProfile> attack, int rollPermille)
    {
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        ArgumentNullException.ThrowIfNull(attack);
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        World = new WorldDirectory(map => new EmuZoneDamage(attack,
            handle => instances[(map, handle)].Defense, rollPermille));
    }
    public void Spawn(int map, int handle, string name, Cell position)
    {
        var definition = catalog.Get(name);
        if (!definition.Fightable) throw new ArgumentException("Not a combat mob", nameof(name));
        if (instances.ContainsKey((map, handle))) throw new ArgumentException("Duplicate mob handle", nameof(handle));
        World.Spawn(map, handle, position, definition.MaxHp, definition.Experience);
        instances.Add((map, handle), definition);
    }
    public MobDefinition Definition(int map, int handle) => instances[(map, handle)];
}
