using FiestaLab.Core;

int checks = 0;
void Check(bool value, string name)
{
    if (!value) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); checks++;
}
var w = new World();
w.Advance(); Check(w.Tick == 0 && !w.Active, "idle map not advanced");
w.Join(1, new(0, 0)); w.Join(2, new(1, 0)); w.Block(new(0, 1));
Check(w.ActivePlayers == 2 && w.Active, "map active");
Check(w.Move(1, new(-1, 0)) == Outcome.Blocked, "map boundary");
Check(w.Move(1, new(0, 1)) == Outcome.Blocked, "blocked cell");
Check(w.Move(1, new(3, 0)) == Outcome.OutOfRange, "reject teleport");
w.Spawn(1, new(3, 0), 20);
Check(w.Attack(1, 1) == Outcome.OutOfRange, "attack range");
Check(w.Move(1, new(1, 0)) == Outcome.Ok && w.Move(1, new(2, 0)) == Outcome.Ok, "walk");
Check(w.Attack(1, 1) == Outcome.Ok && w.Mob(1).Hp == 10, "first attack");
Check(w.Attack(1, 1) == Outcome.Cooldown, "cooldown");
w.Advance(); Check(w.Attack(1, 1) == Outcome.Cooldown, "cooldown at tick one");
w.Advance(); Check(w.Attack(1, 1) == Outcome.Ok && w.Mob(1).Hp == 0, "kill");
Check(w.Player(1).Experience == 5 && w.HasDrop(1), "reward and drop");
Check(w.Attack(1, 1) == Outcome.Missing && w.Player(1).Experience == 5, "no duplicate XP");
Check(w.Loot(2, 1) == Outcome.NotOwner && w.HasDrop(1), "loot ownership");
Check(w.Loot(1, 1) == Outcome.Ok && w.Player(1).Items == 1, "loot awarded");
Check(w.Loot(1, 1) == Outcome.Missing && w.Player(1).Items == 1, "no duplicate item");
w.Join(3, new(0, 0), 10); w.Spawn(2, new(1, 0), 10);
Check(w.Attack(3, 2) == Outcome.Ok, "second mob killed");
Check(w.Loot(3, 2) == Outcome.Full && w.HasDrop(2), "full bag preserves drop");
w.Leave(1); w.Leave(2); w.Leave(3); long t = w.Tick; w.Advance();
Check(w.Tick == t && !w.Active, "deactivation");
Console.WriteLine($"{checks} checks passed");
