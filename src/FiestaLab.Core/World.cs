namespace FiestaLab.Core;

// Synthetic domain. None of these numbers claims to reproduce Fiesta retail.
// Single owner thread: callers must serialize commands; no network or DB yet.
public readonly record struct Cell(int X, int Y)
{
    public long Distance(Cell other) => Math.Abs((long)X - other.X) + Math.Abs((long)Y - other.Y);
}
public readonly record struct PlayerState(Cell Position, long Experience, int Items);
public readonly record struct MobState(Cell Position, int Hp, int MaxHp)
{
    // Base solo reward; no level-gap, party, rate or event modifiers yet.
    public int ExperienceReward { get; init; } = 5;
}
public readonly record struct DropState(Cell Position, int Owner);
public enum Outcome { Ok, Invalid, OutOfRange, Cooldown, Missing, NotOwner, Full, Blocked }

public sealed class World
{
    private const int Size = 32, Capacity = 10, AttackDamage = 10, AttackCooldown = 2;
    private readonly IAttackDamage? attackDamage;
    public World(IAttackDamage? attackDamage = null) => this.attackDamage = attackDamage;
    private readonly Dictionary<int, PlayerState> players = new();
    private readonly Dictionary<int, long> nextAttack = new();
    private readonly Dictionary<int, MobState> mobs = new();
    private readonly Dictionary<int, DropState> drops = new();
    private readonly HashSet<Cell> blocked = new();
    public long Tick { get; private set; }
    public int ActivePlayers => players.Count;
    public bool Active => players.Count != 0;
    private static bool Inside(Cell c) => c.X >= 0 && c.X < Size && c.Y >= 0 && c.Y < Size;
    internal static bool ValidSnapshot(Cell position, long xp, int items, long cooldown) =>
        Inside(position) && xp >= 0 && items >= 0 && items <= Capacity &&
        cooldown >= 0 && cooldown <= AttackCooldown;
    public void Block(Cell c) { if (!Inside(c) || players.Values.Any(p => p.Position == c) || mobs.Values.Any(m => m.Hp > 0 && m.Position == c)) throw new ArgumentException("Invalid obstacle"); blocked.Add(c); }
    public void Join(int id, Cell position, int items = 0)
    {
        if (id <= 0 || !Inside(position) || blocked.Contains(position) || items < 0 || items > Capacity) throw new ArgumentException("Invalid player");
        players.Add(id, new(position, 0, items));
    }
    // Internal, single-owner transfer contract. Remaining ticks are rebased on destination clock.
    internal long RemainingAttackCooldown(int id) =>
        nextAttack.TryGetValue(id, out var next) ? Math.Max(0, next - Tick) : 0;

    internal Outcome AcceptTransfer(int id, PlayerState state, Cell arrival, long cooldown)
    {
        if (id <= 0 || players.ContainsKey(id) || state.Experience < 0 ||
            state.Items < 0 || state.Items > Capacity || cooldown < 0)
            return Outcome.Invalid;
        if (!Inside(arrival) || blocked.Contains(arrival)) return Outcome.Blocked;
        if (cooldown > long.MaxValue - Tick) return Outcome.Invalid;
        players.Add(id, state with { Position = arrival });
        if (cooldown != 0) nextAttack.Add(id, Tick + cooldown);
        return Outcome.Ok;
    }

    // Leave is destructive in this synthetic prototype. Persistence is a separate milestone.
    public bool Leave(int id) { nextAttack.Remove(id); return players.Remove(id); }
    public void Spawn(int id, Cell position, int hp, int experienceReward = 5)
    {
        if (id <= 0 || !Inside(position) || blocked.Contains(position) || hp <= 0 || experienceReward < 0 || drops.ContainsKey(id)) throw new ArgumentException("Invalid mob");
        mobs.Add(id, new MobState(position, hp, hp) { ExperienceReward = experienceReward });
    }
    public PlayerState Player(int id) => players[id];
    public MobState Mob(int id) => mobs[id];
    public bool HasDrop(int id) => drops.ContainsKey(id);
    public void Advance() { if (Active) Tick = checked(Tick + 1); }
    public Outcome Move(int player, Cell target)
    {
        if (!players.TryGetValue(player, out var p)) return Outcome.Missing;
        if (!Inside(target) || blocked.Contains(target)) return Outcome.Blocked;
        if (p.Position.Distance(target) > 1) return Outcome.OutOfRange;
        players[player] = p with { Position = target }; return Outcome.Ok;
    }
    public Outcome Attack(int player, int mob)
    {
        if (!players.TryGetValue(player, out var p) || !mobs.TryGetValue(mob, out var m) || m.Hp == 0) return Outcome.Missing;
        if (p.Position.Distance(m.Position) > 1) return Outcome.OutOfRange;
        if (nextAttack.TryGetValue(player, out var next) && Tick < next) return Outcome.Cooldown;
        int damage = attackDamage?.Calculate(player, p, mob, m) ?? AttackDamage;
        if (damage < 0) throw new InvalidOperationException("Negative damage from module");
        int hp = Math.Max(0, m.Hp - damage);
        long nextTick = checked(Tick + AttackCooldown);
        long xp = hp == 0 ? checked(p.Experience + m.ExperienceReward) : p.Experience;
        nextAttack[player] = nextTick;
        mobs[mob] = m with { Hp = hp };
        if (hp == 0) { players[player] = p with { Experience = xp }; drops.Add(mob, new(m.Position, player)); }
        return Outcome.Ok;
    }
    public Outcome Loot(int player, int drop)
    {
        if (!players.TryGetValue(player, out var p) || !drops.TryGetValue(drop, out var d)) return Outcome.Missing;
        if (d.Owner != player) return Outcome.NotOwner;
        if (p.Position.Distance(d.Position) > 1) return Outcome.OutOfRange;
        if (p.Items == Capacity) return Outcome.Full;
        players[player] = p with { Items = p.Items + 1 }; drops.Remove(drop); return Outcome.Ok;
    }
}
