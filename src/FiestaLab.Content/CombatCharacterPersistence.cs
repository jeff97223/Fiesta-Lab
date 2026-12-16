using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FiestaLab.Core;

namespace FiestaLab.Content;

// Temporary contribution already included in the live/saved maxima.
// Persist separately so filtered states cannot permanently increase them.
public readonly record struct AbnormalResourceBonus(int Hp,int Sp);

// Combat schema deliberately separate from the original Cell-world schema.
public sealed record CombatCharacterSnapshot
{
    public required int Version { get; init; }
    public required int CharacterId { get; init; }
    public required int MapId { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    public required int Hp { get; init; }
    public required int MaxHp { get; init; }
    public required long Experience { get; init; }
    public required int Items { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterInventory? Inventory { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterSpirit? Spirit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterSoulStones? SoulStones { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public SoulStoneCooldowns StoneCooldowns { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? Level { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int,long>? SkillCooldowns { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ushort>? LearnedSkills { get; init; }
    // Null identifies an older untyped save; an empty list is explicit ownership.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ushort>? LearnedPassiveSkills { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<ushort,ushort>? Empowerments {get;init;}
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Money { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CharacterFreeStats FreeStats { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SavedTbCurse? TbCurse { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SavedAbnormalState>? AbnormalStates {get;init;}
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public AbnormalResourceBonus ResourceBonus {get;init;}
    public required bool Eligible { get; init; }
    public required long RemainingCooldown { get; init; }

    internal void Validate()
    {
        if (Version != 2 || CharacterId <= 0 || MapId <= 0 ||
            X is < -1_000_000 or > 1_000_000 || Y is < -1_000_000 or > 1_000_000 ||
            MaxHp <= 0 || Hp < 0 || Hp > MaxHp || Experience < 0 ||
            Items is < 0 or > 10 || RemainingCooldown is < 0 or > int.MaxValue)
            throw new InvalidDataException("Invalid combat character snapshot");
        if(TbCurse is {} curse && (curse.StateId<0 || curse.StateId>=ushort.MaxValue ||
            curse.Strength is <1 or >39 || curse.ElapsedTicks is <0 or >42_949_680 ||
            curse.RemainingTicks<=0 || curse.RemainingTicks>42_949_680-curse.ElapsedTicks))
            throw new InvalidDataException("Invalid persisted curse");
        if(AbnormalStates is {} states&&(states.Count>792||states.Any(s=>!s.IsValid)||states.Select(s=>s.StateId).Distinct().Count()!=states.Count))throw new InvalidDataException("Invalid persisted abnormal states");
        if(ResourceBonus.Hp<0||ResourceBonus.Hp>=MaxHp||ResourceBonus.Sp<0||
            ResourceBonus.Sp>(Spirit?.Maximum??0))throw new InvalidDataException("Invalid persisted resource bonus");
        Inventory?.Validate();
        if(Money is <0) throw new InvalidDataException("Invalid persisted money");
        if(SoulStones is {IsValid:false} || !StoneCooldowns.IsValidRemaining)
            throw new InvalidDataException("Invalid persisted soulstone state");
        if(LearnedSkills is { } known && (known.Count>ushort.MaxValue || known.Contains(ushort.MaxValue) ||
            known.Distinct().Count()!=known.Count)) throw new InvalidDataException("Invalid persisted skill list");
        if(LearnedPassiveSkills is { } passives && (LearnedSkills is null ||
            passives.Count>1000 || passives.Any(id=>id>=1000) ||
            passives.Distinct().Count()!=passives.Count)) throw new InvalidDataException("Invalid persisted passive skill list");
        if(Empowerments is {} emp && emp.Any(k=>LearnedSkills?.Contains(k.Key)!=true||!new SkillEmpowerment(k.Value).IsValid))
            throw new InvalidDataException("Invalid persisted empowerment");
        if (SkillCooldowns is { } delays && (delays.Count>512 || delays.Any(k=>k.Key<0 || k.Key>131071 || k.Value<=0 || k.Value>int.MaxValue)))
            throw new InvalidDataException("Invalid persisted skill cooldown");
        if (Level is 0) throw new InvalidDataException("Invalid persisted level");
        if (Spirit is CharacterSpirit spirit && !spirit.IsValid)
            throw new InvalidDataException("Invalid persisted SP");
    }
}

public interface ICombatCharacterStore
{
    CombatCharacterSnapshot? Load(int id);
    bool Create(CombatCharacterSnapshot snapshot);
    void Save(CombatCharacterSnapshot snapshot);
}

// Single process, local filesystem; no multiwriter or cross-object transaction claim.
public sealed class JsonCombatCharacterStore : ICombatCharacterStore
{
    private readonly string root;
    private const int MaxBytes = 16 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 8
    };
    public JsonCombatCharacterStore(string directory)
    {
        root = Path.Combine(Path.GetFullPath(directory), "combat-v2");
        Directory.CreateDirectory(root);
    }
    private string Filename(int id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        return Path.Combine(root, id.ToString(CultureInfo.InvariantCulture) + ".json");
    }
    public CombatCharacterSnapshot? Load(int id)
    {
        try
        {
            using var stream = new FileStream(Filename(id), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw new InvalidDataException("Snapshot too large");
            var state = JsonSerializer.Deserialize<CombatCharacterSnapshot>(stream, Options)
                ?? throw new InvalidDataException("Empty snapshot");
            state.Validate();
            if (state.CharacterId != id) throw new InvalidDataException("Character ID mismatch");
            return state;
        }
        catch (FileNotFoundException) { return null; }
        catch (JsonException e) { throw new InvalidDataException("Invalid snapshot JSON", e); }
    }
    public bool Create(CombatCharacterSnapshot snapshot)
    {
        snapshot.Validate();
        string target = Filename(snapshot.CharacterId);
        if (File.Exists(target)) return false;
        Write(snapshot, target, false);
        return true;
    }
    public void Save(CombatCharacterSnapshot snapshot)
    {
        snapshot.Validate();
        if (Load(snapshot.CharacterId) is null) throw new FileNotFoundException("Unknown character");
        Write(snapshot, Filename(snapshot.CharacterId), true);
    }
    private void Write(CombatCharacterSnapshot state, string target, bool replace)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(state, Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Snapshot too large");
        string tmp = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(tmp, target, overwrite: replace);
        }
        finally { File.Delete(tmp); }
    }
}

// Trusted owner serializes calls. Never expose this facade as unauthenticated network commands.
public sealed class CombatCharacterSessions(CatalogCombatWorld world, ICombatCharacterStore store)
{
    public Outcome Create(int id, int mapId, PursuitPoint position, int maxHp, CharacterStarterKit? starterKit = null, byte? level = null)
    {
        if (id <= 0 || !world.IsRegistered(mapId) || world.RouteOf(id) is not null ||
            position.X is < -1_000_000 or > 1_000_000 || position.Y is < -1_000_000 or > 1_000_000 ||
            maxHp <= 0) return Outcome.Invalid;
        return store.Create(new CombatCharacterSnapshot
        {
            Version = 2, CharacterId = id, MapId = mapId, X = position.X, Y = position.Y,
            Hp = maxHp, MaxHp = maxHp, Experience = 0, Items = 0, Eligible = true, RemainingCooldown = 0,
            Inventory = starterKit is null ? null : CharacterInventory.FromStarter(starterKit),
            Spirit = starterKit is null ? null : new CharacterSpirit(starterKit.Sp, starterKit.Sp),
            SoulStones = starterKit is null ? null : new CharacterSoulStones(starterKit.HpStones,starterKit.SpStones),
            LearnedSkills=starterKit?.SkillIds.ToArray(),
            Money=starterKit?.Money,
            Level = level
        }) ? Outcome.Ok : Outcome.Invalid;
    }
    public Outcome Connect(int id, ushort handle, CharacterStarterKit? starterKit = null,
        Func<long, byte?>? migrateLevel=null,Func<CombatCharacterSnapshot,CombatCharacterSnapshot>? normalize=null)
    {
        if (id <= 0 || handle == 0 || world.RouteOf(id) is not null) return Outcome.Invalid;
        var state = store.Load(id);
        if (state is null) return Outcome.Missing;
        if (state.CharacterId != id) throw new InvalidDataException("Character ID mismatch");
        // Legacy snapshots never had mutable item state. Preserve the old token count separately.
        if (state.Inventory is null && starterKit is not null)
            state = state with { Inventory = CharacterInventory.FromStarter(starterKit) };
        // Zero SP is a real state, not a missing value.
        if (state.Spirit is null && starterKit is not null)
            state = state with { Spirit = new CharacterSpirit(starterKit.Sp, starterKit.Sp) };
        // Legacy snapshots inherit their historical creation grant, not current defaults.
        if(state.LearnedSkills is null && starterKit is not null)
            state=state with {LearnedSkills=starterKit.SkillIds.ToArray()};
        // Existing characters retain their own historical creation grant; zero is a balance, not a missing value.
        if(state.Money is null && starterKit is not null)
            state=state with {Money=starterKit.Money};
        // Legacy snapshots inherit historical creation counts once. Explicit
        // zero is depleted stock, never a request to refill.
        if(state.SoulStones is null && starterKit is not null)
            state=state with {SoulStones=new(starterKit.HpStones,starterKit.SpStones)};
        if (state.Level is null && migrateLevel is not null)
            state = state with { Level = migrateLevel(state.Experience) };
        if(normalize is not null)state=normalize(state);
        return world.RestoreSnapshot(state,handle);
    }
    public Outcome Checkpoint(CombatRoute route)
    {
        if (world.RouteOf(route.CharacterId) != route) return Outcome.Missing;
        store.Save(world.CaptureSnapshot(route));
        return Outcome.Ok;
    }
    public Outcome Disconnect(CombatRoute route)
    {
        var result = Checkpoint(route);
        if (result != Outcome.Ok) return result;
        if (!world.Leave(route)) throw new InvalidOperationException("Routing invariant broken");
        return Outcome.Ok;
    }
}
