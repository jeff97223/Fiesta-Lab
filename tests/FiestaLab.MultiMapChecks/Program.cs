using FiestaLab.Core;

int count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    count++;
}
bool Reject(Action action)
{
    try { action(); return false; }
    catch (ArgumentException) { return true; }
}
var d = new WorldDirectory();
for (int i = 1; i <= 70; i++) d.Register(i);
Check(d.RegisteredCount == 70, "70 map registrations");
Check(d.LoadedCount == 0 && d.ActiveMapCount == 0, "no initial map allocation");
Check(d.AdvanceActive() == 0, "no idle work");
Check(Reject(() => d.Register(1)), "duplicate registration rejected");
Check(Reject(() => d.Join(71, 1, new(0, 0))) && d.PlayerCount == 0, "unknown map rejected");
Check(Reject(() => d.Join(3, 1, new(-1, 0))) && !d.IsLoaded(3), "failed join leaves no loaded map");
d.Join(1, 1, new(0, 0));
Check(d.LoadedCount == 1 && d.ActiveMapCount == 1 && d.MapOf(1) == 1, "first map lazy loaded");
Check(Reject(() => d.Join(2, 1, new(0, 0))) && !d.IsLoaded(2), "global duplicate player rejected");
d.Join(70, 2, new(0, 0));
Check(d.LoadedCount == 2 && d.ActiveMapCount == 2 && d.PlayerCount == 2, "second map isolated");
d.Spawn(1, 8, new(1, 0), 10);
d.Spawn(70, 8, new(1, 0), 20);
Check(d.Attack(1, 8) == Outcome.Ok && d.Mob(1, 8).Hp == 0 && d.Mob(70, 8).Hp == 20, "local mob identifiers");
Check(d.HasDrop(1, 8) && !d.HasDrop(70, 8), "drops scoped to map");
Check(d.Loot(2, 8) == Outcome.Missing && d.HasDrop(1, 8), "no cross-map loot");
Check(d.Loot(1, 8) == Outcome.Ok && d.Player(1).Items == 1 && d.Player(2).Items == 0, "local loot and inventory");
d.Block(70, new(0, 1));
Check(d.Move(1, new(0, 1)) == Outcome.Ok && d.Move(2, new(0, 1)) == Outcome.Blocked, "independent obstacles");
Check(d.AdvanceActive() == 2 && d.MapTick(1) == 1 && d.MapTick(70) == 1, "active map ticks");
Check(d.Leave(1) && d.MapOf(1) is null && !d.IsActive(1) && d.IsLoaded(1), "last player puts map to sleep");
Check(d.AdvanceActive() == 1 && d.MapTick(1) == 1 && d.MapTick(70) == 2, "sleeping map does not advance");
Check(d.Attack(1, 8) == Outcome.Missing && !d.Leave(1), "disconnected player commands rejected");
d.Join(1, 3, new(0, 0));
Check(d.LoadedCount == 2 && d.IsActive(1) && d.Mob(1, 8).Hp == 0, "reactivation retains map state");
Check(d.AdvanceActive() == 2 && d.MapTick(1) == 2 && d.MapTick(70) == 3, "reactivated tick resumes");
d.Join(70, 4, new(0, 0));
d.Leave(2);
Check(d.IsActive(70) && d.ActiveMapCount == 2, "other player keeps map active");
d.Leave(3); d.Leave(4);
Check(d.PlayerCount == 0 && d.ActiveMapCount == 0 && d.AdvanceActive() == 0, "all maps asleep");
Check(d.RegisteredCount == 70 && d.LoadedCount == 2 && !d.IsLoaded(69), "68 unused maps remain unallocated");
Console.WriteLine($"{count} multi-map checks passed");
if (count != 23) throw new Exception("Unexpected check count");
