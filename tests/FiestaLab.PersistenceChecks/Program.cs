using FiestaLab.Core;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    count++;
}
bool Throws<T>(Action f) where T : Exception
{
    try { f(); return false; }
    catch (Exception e) when (e is T) { return true; }
}
var root = Path.Combine(Path.GetTempPath(), "fiestalab-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    WorldDirectory NewDirectory()
    {
        var result = new WorldDirectory();
        result.Register(1); result.Register(2); return result;
    }
    var d = NewDirectory();
    var store = new JsonCharacterStore(root);
    var fault = new FailingStore(store);
    var sessions = new CharacterSessions(d, fault);
    Check(sessions.Connect(1) == Outcome.Missing && d.LoadedCount == 0, "unknown character is not created on connect");
    Check(sessions.Create(1, 99, new(0, 0)) == Outcome.Invalid, "invalid creation map");
    Check(sessions.Create(1, 1, new(-1, 0)) == Outcome.Invalid, "invalid starting position");
    Check(sessions.Create(1, 1, new(0, 0)) == Outcome.Ok && d.LoadedCount == 0, "create offline");
    Check(sessions.Create(1, 1, new(1, 1)) == Outcome.Invalid && store.Load(1)!.X == 0, "duplicate creation does not overwrite");
    Check(sessions.Connect(1) == Outcome.Ok && d.MapOf(1) == 1, "first connection");
    Check(sessions.Connect(1) == Outcome.Invalid && d.PlayerCount == 1, "duplicate session rejected");
    d.Spawn(1, 10, new(1, 0), 10);
    Check(d.Attack(1, 10) == Outcome.Ok && d.Loot(1, 10) == Outcome.Ok, "earn progress");
    Check(d.Transfer(1, 2, new(3, 4)) == Outcome.Ok, "transfer before save");
    fault.Fail = true;
    Check(Throws<IOException>(() => sessions.Disconnect(1)) && d.MapOf(1) == 2 && d.Player(1).Items == 1, "failed save keeps player active");
    Check(store.Load(1)!.MapId == 1, "failed save retains previous snapshot");
    fault.Fail = false;
    Check(sessions.Disconnect(1) == Outcome.Ok && d.PlayerCount == 0 && d.ActiveMapCount == 0, "save before disconnect");
    var saved = store.Load(1)!;
    Check(saved.MapId == 2 && saved.X == 3 && saved.Y == 4 && saved.Experience == 5 && saved.Items == 1 && saved.Cooldown == 2, "snapshot fields retained");
    Check(sessions.Disconnect(1) == Outcome.Missing, "duplicate disconnect rejected");
    var fresh = NewDirectory();
    var restarted = new CharacterSessions(fresh, new JsonCharacterStore(root));
    Check(restarted.Connect(1) == Outcome.Ok && fresh.MapOf(1) == 2 && fresh.LoadedCount == 1, "fresh world restores saved map");
    Check(fresh.Player(1) == new PlayerState(new(3, 4), 5, 1), "progress survives restart");
    fresh.Spawn(2, 20, new(3, 5), 30);
    Check(fresh.Attack(1, 20) == Outcome.Cooldown, "saved cooldown restored");
    fresh.AdvanceActive();
    Check(fresh.Attack(1, 20) == Outcome.Cooldown, "cooldown remains after one tick");
    fresh.AdvanceActive();
    Check(fresh.Attack(1, 20) == Outcome.Ok && fresh.Mob(2, 20).Hp == 20, "cooldown expires");
    Check(fresh.Move(1, new(4, 4)) == Outcome.Ok && restarted.Disconnect(1) == Outcome.Ok && store.Load(1)!.X == 4, "second save replaces snapshot");
    var invalidWorld = new WorldDirectory(); invalidWorld.Register(1);
    var invalidSession = new CharacterSessions(invalidWorld, store);
    Check(invalidSession.Connect(1) == Outcome.Invalid && invalidWorld.LoadedCount == 0, "missing map does not allocate or connect");
    fresh.Join(2, 2, new(0, 0)); fresh.Block(2, new(4, 4));
    Check(restarted.Connect(1) == Outcome.Blocked && fresh.MapOf(1) is null, "blocked saved position rejected");
    Check(sessions.Create(3, 1, new(0, 0)) == Outcome.Ok, "second character creation");
    var file3 = Path.Combine(root, "3.json");
    File.WriteAllText(file3, "{");
    Check(Throws<InvalidDataException>(() => sessions.Connect(3)) && d.MapOf(3) is null, "corrupt snapshot rejected");
    File.Copy(Path.Combine(root, "1.json"), file3, true);
    Check(Throws<InvalidDataException>(() => sessions.Connect(3)) && d.MapOf(3) is null, "wrong character ID rejected");
    File.WriteAllText(file3, "{\"Version\":1}");
    Check(Throws<InvalidDataException>(() => sessions.Connect(3)), "missing required fields rejected");
    File.WriteAllText(file3, new string(' ', 16385));
    Check(Throws<InvalidDataException>(() => sessions.Connect(3)), "oversized snapshot rejected");
    Check(!Directory.EnumerateFiles(root, "*.tmp").Any(), "no leftover temporary files");
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"{count} persistence checks passed");
if (count != 28) throw new Exception("Unexpected check count");

sealed class FailingStore(ICharacterStore inner) : ICharacterStore
{
    public bool Fail { get; set; }
    public CharacterSnapshot? Load(int id) => inner.Load(id);
    public bool Create(CharacterSnapshot state) => inner.Create(state);
    public void Save(CharacterSnapshot state)
    {
        if (Fail) throw new IOException("synthetic failure");
        inner.Save(state);
    }
}
