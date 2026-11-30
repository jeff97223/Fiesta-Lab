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

// All rows are synthetic. Write and read three SHN tables using the existing Collab reader.
var weak = Info(0, "FixtureWeak", 200);
var strong = Info(20, "FixtureStrong", 1000);
var npc = Info(30, "FixtureNpc", 0, 1, 6);
var magic = Info(40, "FixtureMagic", 500);
var bad = Info(50, "FixtureBad", 500);
var unknown = Info(60, "FixtureUnknown", 500, 0, 32);
var noWeapon = Info(70, "FixtureNoWeapon", 500);
var unsupported = Info(80, "FixtureUnsupported", 500);
var weakWeapon = Attack(0, "FixtureWeak"); weakWeapon["MinWC"] = 400u; weakWeapon["MaxWC"] = 400u; weakWeapon["Range"] = (ushort)10;
var strongWeapon = Attack(20, "FixtureStrong"); strongWeapon["MinWC"] = 400u; strongWeapon["MaxWC"] = 400u; strongWeapon["Range"] = (ushort)10;
var magicWeapon = Attack(40, "FixtureMagic", "-", 1);
var badWeapon = Attack(50, "FixtureBad"); badWeapon["MinWC"] = 21u; badWeapon["MaxWC"] = 20u;
string[] ic = ["ID", "Level", "MaxHP", "IsNPC", "Type"], sc = ["ID", "Con", "AC", "MonEXP", "EnemyDetectType", "DetectCha", "CutInterval", "CutNonAT", "FollowCha", "WalkChase", "ResetInterval", "Return2Regen"];
var root = Path.Combine(Path.GetTempPath(), "fiesta-catalog-map-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
    await parser.WriteAsync(Path.Combine(root, "MobInfo.shn"), [Make("MobInfo", ic, weak, strong, npc, magic, bad, unknown, noWeapon, unsupported)]);
    await parser.WriteAsync(Path.Combine(root, "MobInfoServer.shn"), [Make("MobInfoServer", sc,
        Server(20, "FixtureStrong", 300, 240, 31, 1), Server(0, "FixtureWeak", 150, 120),
        Server(30, "FixtureNpc", 0, 0, 0), Server(40, "FixtureMagic", 1, 2),
        Server(50, "FixtureBad", 1, 2), Server(60, "FixtureUnknown", 1, 2),
        Server(70, "FixtureNoWeapon", 1, 2), Server(80, "FixtureUnsupported", 1, 2, detect: 3))]);
    await parser.WriteAsync(Path.Combine(root, "MobWeapon.shn"), [Table("MobWeapon", cols, weakWeapon, strongWeapon, magicWeapon, badWeapon)]);
    var mobs = await MobCatalog.LoadAsync(root);
    var weapons = await MobWeaponCatalog.LoadAsync(root, mobs);
    Check(mobs.Count == 8 && weapons.AttackCount == 4, "three SHN catalogues decoded");
    CatalogCombatMap Map(int id) => new(id, 64, mobs, weapons, new OpenNavigation(), (_, _, _) => true,
        _ => new PlayerAttackRules(50, 5, 1000), _ => new(60, 300, 400, 400),
        _ => new(60, 150, 120),
        (_, w) => new(300, w.Range, new(3, 10, 5), new(2, 5), 1, true), 500);
    var a = Map(1); var b = Map(2);
    TargetIdentity p = new(1, 1);
    a.Roster.Add(p, 10, 0, 500); b.Roster.Add(p, 45, 0, 500);
    a.Spawn(1, "fixtureweak", new(0, 0)); b.Spawn(1, "FixtureStrong", new(0, 0));
    a.Spawn(2, "FixtureWeak", new(10000, 0));
    Check(a.Health(1).Hp == 200 && b.Health(1).Hp == 1000, "SHN HP on new map actors");
    Check(ReferenceEquals(a.Definition(1), a.Definition(2)) && a.Definition(1).Id == 0, "shared immutable zero-ID definition");
    Check(a.Weapon(1).Range == 10 && a.Weapon(1).MinPhysical == 400, "normal weapon attached");
    Check(Reject<ArgumentException>(() => a.Spawn(1, "FixtureWeak", new(0, 0))), "duplicate runtime handle rejected");
    Check(Reject<ArgumentException>(() => a.Spawn(3, "FixtureNpc", new(0, 0))), "NPC excluded");
    Check(Reject<ArgumentException>(() => a.Spawn(3, "FixtureUnknown", new(0, 0))), "unknown mob family excluded");
    Check(Reject<ArgumentException>(() => a.Spawn(3, "FixtureUnsupported", new(0, 0))), "unsupported AI policy excluded");
    Check(Reject<ArgumentException>(() => a.Spawn(3, "FixtureMagic", new(0, 0))), "magic not silently replaced");
    Check(Reject<ArgumentException>(() => a.Spawn(3, "FixtureBad", new(0, 0))), "anomalous weapon excluded");
    Check(Reject<ArgumentException>(() => a.Spawn(3, "FixtureNoWeapon", new(0, 0))) && a.MobCount == 2, "no weapon fallback and no partial spawn");
    Check(a.Tick(0).Mobs.All(m => m.Result.Event == MobStrikeEvent.None), "passive SHN policy idle");
    Check(b.Tick(0).Mobs.Single().Result.Motion.Decision.Target == p && b.Position(1) == new PursuitPoint(3, 0), "aggressive SHN policy moves using imported chase threshold");
    Check(a.Attack(p, 1, 1).Hit?.AppliedDamage == 158 && a.Health(1).Hp == 42, "player attack uses SHN weak defence");
    Check(a.Tick(1).Mobs.First().Result.Event == MobStrikeEvent.Started, "passive retaliates after damage");
    Check(a.Tick(3).Mobs.First().Result.AppliedDamage == 158 && a.Roster.Hp(p) == 342, "mob retaliation uses attached weapon and real formula");
    Check(b.Attack(p, 1, 1).Hit?.AppliedDamage == 79 && b.Health(1).Hp == 921, "player attack uses SHN strong defence on separate map");
    var kill = a.Attack(p, 1, 6).Hit ?? throw new Exception("Missing lethal result");
    Check(kill.Killed && kill.ExperienceAwarded == 17 && a.Roster.Progress(p).Experience == 17, "SHN MonEXP reaches new map rewards");
    Check(a.Health(2).Hp == 200 && b.Roster.Progress(p).Experience == 0, "instances and maps independent");
    long drop = kill.DropId ?? throw new Exception("Missing token");
    Check(a.FindDrop(drop)?.Owner == p && a.TryLoot(drop, p, 10) == Outcome.Ok && a.Roster.Progress(p).Items == 1, "optional synthetic token collected");
    Check(a.RemoveMob(1) && Reject<KeyNotFoundException>(() => a.Definition(1)), "remove runtime mapping");
    a.Spawn(1, "FixtureStrong", new(0, 0));
    Check(a.Health(1).Hp == 1000 && a.Definition(1).Id == 20 && a.Attack(p, 1, 11).Hit?.AppliedDamage == 79, "fresh spawn uses replacement definition defence");
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"{count} catalogue combat checks passed");
if (count != 22) throw new Exception("Unexpected check count");

sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
