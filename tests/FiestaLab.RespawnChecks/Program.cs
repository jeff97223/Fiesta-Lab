using FiestaLab.Core;
using FiestaLab.EmuZone;
using FiestaLab.Content;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
bool Reject<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (Exception e) when (e is T) { return true; }
}
ColumnDefinition Text() => new() { Name = "InxName", Type = ColumnType.String, Length = 32, SourceTypeCode = 9 };
ColumnDefinition Num(string n) => new() { Name = n, Type = ColumnType.UInt32, Length = 4, SourceTypeCode = 3 };
TableEntry Make(string name, string[] fields, params Dictionary<string, object?>[] rows) => new()
{
    Schema = new TableSchema { TableName = name, SourceFormat = "shn",
        Columns = [Text(), .. fields.Select(Num)],
        Metadata = new() { ["cryptHeader"] = Convert.ToBase64String(new byte[32]), ["header"] = 1818316900u } },
    Rows = rows
};
Dictionary<string, object?> Info(uint id, string name, uint hp, uint npc = 0, uint type = 3) =>
    new() { ["InxName"] = name, ["ID"] = id, ["Level"] = 60u, ["MaxHP"] = hp, ["IsNPC"] = npc, ["Type"] = type };
Dictionary<string, object?> Server(uint id, string name, uint con, uint ac, uint xp = 17, uint detect = 0) =>
    new() { ["InxName"] = name, ["ID"] = id, ["Con"] = con, ["AC"] = ac, ["MonEXP"] = xp, ["EnemyDetectType"] = detect, ["DetectCha"] = 100u, ["CutInterval"] = 500u, ["CutNonAT"] = 20000u, ["FollowCha"] = 1500u, ["WalkChase"] = 80u, ["ResetInterval"] = 0u, ["Return2Regen"] = 1u };
ColumnDefinition Col(string name, int type, int length) => new()
{
    Name = name, SourceTypeCode = type, Length = length,
    Type = type == 9 ? ColumnType.String : length == 2 ? ColumnType.UInt16 : ColumnType.UInt32
};
TableEntry Table(string name, IReadOnlyList<ColumnDefinition> cols, params Dictionary<string, object?>[] rows) => new()
{
    Schema = new TableSchema { TableName = name, SourceFormat = "shn", Columns = cols,
        Metadata = new() { ["cryptHeader"] = Convert.ToBase64String(new byte[32]), ["header"] = 1818316900u } },
    Rows = rows
};
ColumnDefinition[] cols = [
    Col("ID", 3, 4), Col("InxName", 9, 33), Col("Skill", 9, 32), Col("AtkSpd", 2, 2),
    Col("BlastRate", 2, 2), Col("AtkDly", 2, 2), Col("SwingTime", 2, 2), Col("HitTime", 2, 2),
    Col("AtkType", 11, 4), Col("MinWC", 3, 4), Col("MaxWC", 3, 4), Col("TH", 2, 2),
    Col("MinMA", 3, 4), Col("MaxMA", 3, 4), Col("MH", 2, 2), Col("Range", 2, 2),
    Col("MopAttackTarget", 11, 4), Col("HitType", 11, 4), Col("StaName", 9, 33),
    Col("StaStrength", 2, 2), Col("StaRate", 2, 2), Col("AggroInitialize", 2, 2)
];
Dictionary<string, object?> Attack(uint id, string name, string skill = "-", uint hit = 0)
{
    var r = cols.ToDictionary(c => c.Name, c => c.Type == ColumnType.String ? (object?)"" :
        c.Type == ColumnType.UInt16 ? (object)(ushort)0 : 0u);
    r["ID"] = id; r["InxName"] = name; r["Skill"] = skill; r["HitType"] = hit;
    r["MinWC"] = 10u; r["MaxWC"] = 20u; r["MinMA"] = 30u; r["MaxMA"] = 40u;
    r["SwingTime"] = (ushort)1000; r["HitTime"] = (ushort)500; r["Range"] = (ushort)35;
    return r;
}

var info = Info(0, "RespawnFixture", 200);
var server = Server(0, "RespawnFixture", 150, 120, 17);
var weapon = Attack(0, "RespawnFixture");
weapon["MinWC"] = 400u; weapon["MaxWC"] = 400u; weapon["Range"] = (ushort)10;
string[] ic = ["ID", "Level", "MaxHP", "IsNPC", "Type"], sc = ["ID", "Con", "AC", "MonEXP", "EnemyDetectType", "DetectCha", "CutInterval", "CutNonAT", "FollowCha", "WalkChase", "ResetInterval", "Return2Regen"];
var mobs = MobCatalog.FromTables(Make("MobInfo", ic, info), Make("MobInfoServer", sc, server));
var weapons = MobWeaponCatalog.FromTable(Table("MobWeapon", cols, weapon), mobs);
var nav = new ToggleNavigation();
CatalogCombatMap Map(int mapId, int delay, bool sleep = true, bool fast = true) =>
    new(mapId, 64, mobs, weapons, nav, (_, _, _) => true,
        _ => new PlayerAttackRules(50, 5, 1000), _ => new(60, 300, 400, 400),
        _ => new(60, 150, 120),
        (_, w) => new(300, w.Range, new(3, 10, 5), new(2, 5), 1, true, delay), 500, sleep, fast);
TargetIdentity p = new(1, 1);
var a = Map(1, 10); var other = Map(2, 10);
a.Roster.Add(p, 10, 0, 1000); other.Roster.Add(p, 10, 0, 1000);
a.Spawn(1, "RespawnFixture", new(0, 0)); other.Spawn(1, "RespawnFixture", new(0, 0));
Check(a.Attack(p, 1, 0).Hit?.AppliedDamage == 158 && a.PendingRespawns == 0, "no timer before death");
a.Tick(0);
var killed = a.Attack(p, 1, 5).Hit ?? throw new Exception("Missing kill");
long drop = killed.DropId ?? throw new Exception("Missing drop");
Check(killed.Killed && a.PendingRespawns == 1 && a.Health(1).Hp == 0, "death schedules exactly one timer");
Check(a.Attack(p, 1, 5).Outcome == Outcome.Missing && a.PendingRespawns == 1, "duplicate kill cannot schedule again");
Check(a.Roster.Progress(p).Experience == 17 && other.Health(1).Hp == 200 && other.PendingRespawns == 0, "reward and map isolation");
a.Roster.Remove(p);
var drained = a.Tick(6);
Check(!drained.Sleeping && drained.Mobs.Single().Result.Event == MobStrikeEvent.Cancelled, "dead pending strike drained");
Check(a.Tick(7).Sleeping && a.Health(1).Hp == 0, "map sleeps with future timer");
Check(a.Tick(14).RespawnedMobIds.Count == 0 && a.Health(1).Hp == 0, "no early respawn");
Check(Reject<ArgumentException>(() => a.Tick(14)), "duplicate time rejected before timer processing");
var due = a.Tick(15);
Check(due.Sleeping && due.RespawnedMobIds.SequenceEqual(new[]{1}) && a.PendingRespawns == 0, "due timer runs even on sleeping map");
Check(a.Health(1) == new MapMobHealth(200, 200) && a.Position(1) == new PursuitPoint(0, 0), "fresh HP and original spawn");
Check(a.FindDrop(drop)?.Id == drop && a.DropCount == 1, "old loot independent of replacement");
Check(!a.Tick(16).Sleeping && a.Tick(17).Sleeping, "replacement invalidates sleep once");
a.Roster.Add(p, 10, 0, 1000, initialExperience: 17);
Check(a.Tick(18).Mobs.Single().Result.Event == MobStrikeEvent.None, "fresh passive mob has no old hate or pending attack");
Check(a.Attack(p, 1, 19).Hit?.AppliedDamage == 158, "new life can be attacked");
var killedAgain = a.Attack(p, 1, 24).Hit ?? throw new Exception("Missing second kill");
Check(killedAgain.Killed && killedAgain.DropId != drop && a.PendingRespawns == 1 && a.Roster.Progress(p).Experience == 34, "next life rewards independently");
nav.Open = false;
Check(a.Tick(34).RespawnedMobIds.Count == 0 && a.PendingRespawns == 1 && !a.Health(1).Alive, "blocked spawn defers safely");
nav.Open = true;
Check(a.Tick(35).RespawnedMobIds.SequenceEqual(new[]{1}) && a.Health(1).Alive, "blocked spawn retries");
a.Attack(p, 1, 36); a.Attack(p, 1, 41);
Check(a.PendingRespawns == 1 && a.RemoveMob(1) && a.PendingRespawns == 0, "manual removal cancels timer");
a.Spawn(1, "RespawnFixture", new(3, 0));
Check(a.Tick(51).RespawnedMobIds.Count == 0 && a.Position(1) == new PursuitPoint(3, 0), "old timer cannot replace manual spawn");
var zero = Map(3, 0, false, false); zero.Roster.Add(p, 10, 0, 1000); zero.Spawn(1, "RespawnFixture", new(0, 0));
zero.Attack(p, 1, 0); zero.Attack(p, 1, 5);
Check(zero.PendingRespawns == 0 && !zero.Tick(100).Sleeping && !zero.Health(1).Alive, "zero delay disables automatic respawn and reference switches work");
var invalid = Map(4, -1);
Check(Reject<ArgumentException>(() => invalid.Spawn(1, "RespawnFixture", new(0, 0))) && invalid.MobCount == 0, "negative delay rejected without partial spawn");
var batch = Map(5, 10); TargetIdentity q = new(2, 1);
batch.Roster.Add(p, 10, 0, 1000); batch.Roster.Add(q, 10, 0, 1000);
batch.Spawn(2, "RespawnFixture", new(0, 0)); batch.Spawn(1, "RespawnFixture", new(0, 0));
batch.Attack(p, 2, 0); batch.Attack(q, 1, 0); batch.Attack(p, 2, 5); batch.Attack(q, 1, 5);
Check(batch.Tick(20).RespawnedMobIds.SequenceEqual(new[]{1,2}) && batch.PendingRespawns == 0, "late tick handles simultaneous timers in stable ID order");
Console.WriteLine($"{count} catalogue respawn checks passed");
if (count != 22) throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool Open { get; set; } = true;
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => Open;
}
