using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiestaLab.Core;

// Versioned scalar DTO, independent of a concrete store or network transport.
public sealed record CharacterSnapshot
{
    public required int Version { get; init; }
    public required int CharacterId { get; init; }
    public required int MapId { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    public required long Experience { get; init; }
    public required int Items { get; init; }
    public required long Cooldown { get; init; }

    internal void Validate()
    {
        if (Version != 1 || CharacterId <= 0 || MapId <= 0 ||
            !World.ValidSnapshot(new(X, Y), Experience, Items, Cooldown))
            throw new InvalidDataException("Invalid character snapshot");
    }
}

public interface ICharacterStore
{
    CharacterSnapshot? Load(int id);
    bool Create(CharacterSnapshot state);
    void Save(CharacterSnapshot state);
}

// Local test store. Single trusted process, not a database transaction or multi-writer protocol.
public sealed class JsonCharacterStore : ICharacterStore
{
    private const int MaxBytes = 16 * 1024;
    private readonly string root;
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };
    public JsonCharacterStore(string directory)
    {
        root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
    }
    private string Filename(int id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        return Path.Combine(root, id.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");
    }
    public CharacterSnapshot? Load(int id)
    {
        try
        {
            using var stream = new FileStream(Filename(id), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw new InvalidDataException("Snapshot too large");
            var state = JsonSerializer.Deserialize<CharacterSnapshot>(stream, Options)
                ?? throw new InvalidDataException("Empty snapshot");
            state.Validate();
            if (state.CharacterId != id) throw new InvalidDataException("Character ID mismatch");
            return state;
        }
        catch (FileNotFoundException) { return null; }
        catch (JsonException e) { throw new InvalidDataException("Invalid snapshot JSON", e); }
    }
    public bool Create(CharacterSnapshot state)
    {
        state.Validate();
        string target = Filename(state.CharacterId);
        if (File.Exists(target)) return false;
        Write(state, target, false);
        return true;
    }
    public void Save(CharacterSnapshot state)
    {
        state.Validate();
        string target = Filename(state.CharacterId);
        if (Load(state.CharacterId) is null) throw new FileNotFoundException("Unknown character", target);
        Write(state, target, true);
    }
    private void Write(CharacterSnapshot state, string target, bool replace)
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

// Trusted single-owner facade; identity/authentication must be enforced by a future server layer.
public sealed class CharacterSessions(WorldDirectory world, ICharacterStore store)
{
    public Outcome Create(int id, int mapId, Cell position)
    {
        if (id <= 0 || !world.IsRegistered(mapId) || world.MapOf(id) is not null ||
            !World.ValidSnapshot(position, 0, 0, 0)) return Outcome.Invalid;
        return store.Create(new CharacterSnapshot
        {
            Version = 1, CharacterId = id, MapId = mapId, X = position.X, Y = position.Y,
            Experience = 0, Items = 0, Cooldown = 0
        }) ? Outcome.Ok : Outcome.Invalid;
    }
    public Outcome Connect(int id)
    {
        if (id <= 0 || world.MapOf(id) is not null) return Outcome.Invalid;
        var state = store.Load(id);
        if (state is null) return Outcome.Missing;
        if (state.CharacterId != id) throw new InvalidDataException("Character ID mismatch");
        return world.Restore(state);
    }
    public Outcome Disconnect(int id)
    {
        if (world.MapOf(id) is null) return Outcome.Missing;
        store.Save(world.Capture(id));
        if (!world.Leave(id)) throw new InvalidOperationException("Routing invariant broken");
        return Outcome.Ok;
    }
}
