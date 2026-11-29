using FiestaLab.Core;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    count++;
}
var d = new WorldDirectory();
for (int i = 1; i <= 70; i++) d.Register(i);
d.Join(2, 2, new(0, 0));
d.Block(2, new(0, 1));
for (int i = 0; i < 7; i++) d.AdvanceActive();
d.Join(1, 1, new(0, 0), 1);
Check(d.Transfer(999, 2, new(0, 0)) == Outcome.Missing, "unknown player rejected");
Check(d.Transfer(1, 71, new(0, 0)) == Outcome.Invalid && d.MapOf(1) == 1, "unknown destination rejected");
Check(d.Transfer(1, 1, new(0, 0)) == Outcome.Invalid && d.Player(1).Position == new Cell(0, 0), "same map transfer rejected");
Check(d.Transfer(1, 3, new(-1, 0)) == Outcome.Blocked && !d.IsLoaded(3), "invalid arrival does not load map");
Check(d.Transfer(1, 2, new(0, 1)) == Outcome.Blocked && d.MapOf(1) == 1 && d.Player(1).Items == 1, "blocked arrival preserves source");
d.Spawn(1, 10, new(1, 0), 10);
Check(d.Attack(1, 10) == Outcome.Ok && d.Player(1).Experience == 5 && d.HasDrop(1, 10), "kill before transfer");
Check(d.Transfer(1, 2, new(0, 0)) == Outcome.Ok && d.MapOf(1) == 2, "transfer to loaded destination");
Check(d.Player(1).Experience == 5 && d.Player(1).Items == 1 && d.Player(1).Position == new Cell(0, 0), "state preserved");
Check(!d.IsActive(1) && d.IsActive(2) && d.PlayerCount == 2, "membership and activation updated");
Check(d.HasDrop(1, 10) && d.Loot(1, 10) == Outcome.Missing, "drop stays on source map");
d.Spawn(2, 20, new(1, 0), 30);
Check(d.Attack(1, 20) == Outcome.Cooldown && d.Mob(2, 20).Hp == 30, "cooldown carried to advanced target clock");
Check(d.AdvanceActive() == 1 && d.Attack(1, 20) == Outcome.Cooldown, "cooldown after one tick");
Check(d.AdvanceActive() == 1 && d.Attack(1, 20) == Outcome.Ok && d.Mob(2, 20).Hp == 20, "cooldown expires after two ticks");
Check(d.Transfer(1, 3, new(4, 4)) == Outcome.Ok && d.LoadedCount == 3 && d.IsActive(3), "transfer lazily loads new map");
Check(d.IsActive(2) && d.PlayerCount == 2, "other player keeps source active");
Check(d.Player(1).Experience == 5 && d.Player(1).Items == 1, "second transfer preserves rewards");
d.Spawn(3, 30, new(4, 5), 20);
Check(d.Attack(1, 30) == Outcome.Cooldown, "cooldown survives transfer to clock zero");
Check(d.Transfer(1, 1, new(0, 0)) == Outcome.Ok && d.IsActive(1) && !d.IsActive(3), "return reactivates original map");
Check(d.Loot(1, 10) == Outcome.Ok && d.Player(1).Items == 2, "original drop remains accessible on return");
Check(d.Loot(1, 10) == Outcome.Missing, "no duplicate loot after transfer");
Check(d.PlayerCount == 2 && d.ActiveMapCount == 2, "membership invariant after repeated transfers");
Console.WriteLine($"{count} transfer checks passed");
if (count != 21) throw new Exception("Unexpected check count");
