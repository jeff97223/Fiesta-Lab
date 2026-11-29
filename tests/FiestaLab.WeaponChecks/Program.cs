using FiestaLab.Content;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Cryptography;

if (args.Length != 0)
{
    if (args.Length != 1) throw new ArgumentException("Supply a single reviewed NA2016 Shine directory");
    // Verify exactly the three data files audited by Fiesta Lab; do not run historical binaries.
    var expected = new Dictionary<string, string>
    {
        ["MobInfo.shn"] = "460ff007650cda7a8d8795978dcadd277a5fc26848fc54118ae50974f9a72875",
        ["MobInfoServer.shn"] = "4c7d156c304eb377653eb313842cb7f1ca616137ec045c206f07ca377bf3ce14",
        ["MobWeapon.shn"] = "8903208b0f47a24e2e56a30c6176c2e9ea4956480744bbed21404a6adcf7040e"
    };
    foreach (var (name, hash) in expected)
    {
        using var f = File.OpenRead(Path.Combine(args[0], name));
        if (!Convert.ToHexString(SHA256.HashData(f)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected fixture hash: " + name);
    }
    var realMobs = await MobCatalog.LoadAsync(args[0]);
    var realWeapons = await MobWeaponCatalog.LoadAsync(args[0], realMobs);
    if (realMobs.Count != 2878 || realWeapons.GroupCount != 2834 ||
        realWeapons.AttackCount != 5815 || realWeapons.IssueCount != 12)
        throw new Exception("NA2016 aggregate mismatch");
    Console.WriteLine("Reviewed NA2016: 2878 mobs, 2834 groups, 5815 attacks, 12 flagged rows");
    return;
}

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
bool Reject(Action action)
{
    try { action(); return false; }
    catch (InvalidDataException) { return true; }
}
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
Dictionary<string, object?> Mob(uint id, string name) => new()
{
    ["ID"] = id, ["InxName"] = name, ["Level"] = 10u, ["MaxHP"] = 100u, ["IsNPC"] = 0u, ["Type"] = 3u
};
Dictionary<string, object?> Server(uint id, string name) => new()
{
    ["ID"] = id, ["InxName"] = name, ["Con"] = 1u, ["AC"] = 2u, ["MonEXP"] = 5u, ["EnemyDetectType"] = 1u, ["DetectCha"] = 100u, ["CutInterval"] = 500u, ["CutNonAT"] = 20000u, ["FollowCha"] = 1500u, ["WalkChase"] = 80u, ["ResetInterval"] = 0u, ["Return2Regen"] = 1u
};
var mobs = MobCatalog.FromTables(Table("MobInfo", [], Mob(0, "FixtureA"), Mob(2, "FixtureB"), Mob(3, "FixtureC")),
    Table("MobInfoServer", [], Server(0, "FixtureA"), Server(2, "FixtureB"), Server(3, "FixtureC")));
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
var a = Attack(0, "FixtureA");
var skill = Attack(0, "FixtureA", "SyntheticSkill", 1);
var bad = Attack(2, "FixtureB"); bad["MinWC"] = 21u; bad["HitTime"] = (ushort)1100;
var good = Attack(2, "FixtureB");
var folder = Path.Combine(Path.GetTempPath(), "fiesta-weapon-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
try
{
    var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
    await parser.WriteAsync(Path.Combine(folder, "MobWeapon.shn"), [Table("MobWeapon", cols, a, bad, skill, good)]);
    var catalog = await MobWeaponCatalog.LoadAsync(folder, mobs);
    Check(catalog.AttackCount == 4 && catalog.GroupCount == 2, "real schema roundtrip with synthetic rows");
    var rows = catalog.ForMob("fixturea");
    Check(rows.Count == 2 && rows[0].MobId == 0 && rows[1].MobId == 0, "repeated definition ID preserved");
    Check(rows[0].Index == 0 && rows[1].Index == 1 && rows[1].Skill == "SyntheticSkill", "per-mob order preserved");
    Check(rows[0].SwingTime == 1000 && rows[0].HitTime == 500 && rows[0].Range == 35, "raw timing and range retained");
    Check(rows[1].HitType == 1 && rows[1].MinMagical == 30 && rows[1].MaxMagical == 40, "magical values retained");
    Check(rows[0].StatusName == "", "empty status retained");
    Check(ReferenceEquals(catalog.NormalAgainstPlayer("FixtureA"), rows[0]), "normal attack uses index zero");
    Check(catalog.IssueCount == 1 && catalog.ForMob("FixtureB")[0].Issues ==
        (WeaponIssue.InvertedPhysical | WeaponIssue.HitAfterSwing), "anomalies flagged without deleting row");
    Check(catalog.ForMob("FixtureB")[0].MinPhysical == 21 && catalog.ForMob("FixtureB")[0].MaxPhysical == 20, "inverted range not silently normalized");
    Check(catalog.NormalAgainstPlayer("FixtureB") is null && catalog.ForMob("FixtureB").Count == 2, "no fallback to later valid row");
    Check(catalog.ForMob("FixtureC").Count == 0 && catalog.NormalAgainstPlayer("FixtureC") is null, "mob without weapon accepted");
    Check(Reject(() => MobWeaponCatalog.FromTable(Table("Wrong", cols, a), mobs)), "wrong table rejected");
    Check(Reject(() => MobWeaponCatalog.FromTable(Table("MobWeapon", cols, Attack(7, "FixtureA")), mobs)), "ID mismatch rejected");
    Check(Reject(() => MobWeaponCatalog.FromTable(Table("MobWeapon", cols, Attack(7, "Unknown")), mobs)), "orphan rejected");
    var missing = new Dictionary<string, object?>(a); missing.Remove("Range");
    Check(Reject(() => MobWeaponCatalog.FromTable(Table("MobWeapon", cols, missing), mobs)), "missing column rejected");
    var none = MobWeaponCatalog.FromTable(Table("MobWeapon", cols, Attack(0, "FixtureA", "-", 2)), mobs);
    Check(none.NormalAgainstPlayer("FixtureA") is null && none.AttackCount == 1, "non-hit attack retained but not selected");
    var unknown = MobWeaponCatalog.FromTable(Table("MobWeapon", cols, Attack(0, "FixtureA", "-", 9)), mobs);
    Check(unknown.IssueCount == 1 && unknown.NormalAgainstPlayer("FixtureA") is null, "unknown hit type quarantined");
    var firstSkill = MobWeaponCatalog.FromTable(Table("MobWeapon", cols, skill, a), mobs);
    Check(firstSkill.NormalAgainstPlayer("FixtureA") is null, "skill-first group not reordered");
}
finally { Directory.Delete(folder, true); }
Console.WriteLine($"{count} weapon catalogue checks passed");
if (count != 18) throw new Exception("Unexpected check count");
