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
var a = Info(10, "FixtureWeak", 1000); var b = Info(20, "FixtureStrong", 1200); var n = Info(30, "FixtureNpc", 0, 1, 6);
var x = Server(10, "FixtureWeak", 150, 120); var y = Server(20, "FixtureStrong", 300, 240, 31); var z = Server(30, "FixtureNpc", 0, 0);
string[] ic = ["ID", "Level", "MaxHP", "IsNPC", "Type"], sc = ["ID", "Con", "AC", "MonEXP", "EnemyDetectType", "DetectCha", "CutInterval", "CutNonAT", "FollowCha", "WalkChase", "ResetInterval", "Return2Regen"];
var root = Path.Combine(Path.GetTempPath(), "fiesta-mob-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
    await parser.WriteAsync(Path.Combine(root, "MobInfo.shn"), [Make("MobInfo", ic, a, b, n)]);
    await parser.WriteAsync(Path.Combine(root, "MobInfoServer.shn"), [Make("MobInfoServer", sc, y, z, x)]);
    string activePath=Path.Combine(root,"ActiveSkill.shn"),passivePath=Path.Combine(root,"PassiveSkill.shn");
    Dictionary<string,object?> Passive(uint id,string name,uint amount)=>
        new(){["ID"]=id,["InxName"]=name,["MaxSP"]=amount,["Intel"]=0u,["TB"]=0u};
    var shared=Passive(11,"SharedTypedFixture",900);
    var first=Passive(21,"LowerFixture",100);
    var last=Passive(24,"HigherFixture",200);
    first["Intel"]=15u; first["TB"]=12u; last["TB"]=22u;
    foreach(var row in new[]{shared,first,last})
        foreach(string name in new[]{"WCRateUp","MARateUp","HealUPRate","KeepTimeBuffUPRate"}) row[name]=0u;
    first["WCRateUp"]=40u;last["WCRateUp"]=150u;first["MARateUp"]=59u;
    first["HealUPRate"]=50u;last["HealUPRate"]=100u;last["KeepTimeBuffUPRate"]=250u;
    string[] passiveColumns=["ID","MaxSP","Intel","TB","WCRateUp","MARateUp","HealUPRate","KeepTimeBuffUPRate"];
    await parser.WriteAsync(activePath,[Make("ActiveSkill",["ID","MaxSP"],shared)]);
    await parser.WriteAsync(passivePath,[Make("PassiveSkill",passiveColumns,last,shared,first)]);
    var initialPassives=await StarterSkillCatalog.LoadAsync(activePath,passivePath);
    Check(initialPassives.PassiveMaxSp(new ushort[]{24,11,21})==200&&
        initialPassives.PassiveMaxSp(new ushort[]{11})==0,
        "SHN MaxSP follows native learned ID order and does not infer a passive from an overlapping ID");
    var legacyTyped=initialPassives.MigrateLegacy(new ushort[]{11,21});
    Check(legacyTyped.Active.SequenceEqual(new ushort[]{11}) && legacyTyped.Passive.SequenceEqual(new ushort[]{21}) &&
          initialPassives.TypedPassiveMaxSp(new ushort[]{11})==900,
          "typed passive ID can share an active ID, while legacy migration grants no inferred colliding passive");
    Check(initialPassives.PassiveParameters(new ushort[]{24,21})==new PermanentPassive(15,22)
        {PhysicalRateDelta=150,MagicalRateDelta=59,HealRateDelta=100,BuffTimeRateDelta=250},
          "native passive slots independently use last nonzero by ID, never summed ranks");
    last["MaxSP"]=325u;
    await parser.WriteAsync(passivePath,[Make("PassiveSkill",passiveColumns,last,shared,first)]);
    var reloadedPassives=await StarterSkillCatalog.LoadAsync(activePath,passivePath);
    Check(reloadedPassives.PassiveMaxSp(new ushort[]{21,24})==325&&
        initialPassives.PassiveMaxSp(new ushort[]{21,24})==200,
        "the same loader and engine use an edited passive SHN without recompilation");
    var catalog = await MobCatalog.LoadAsync(root);
    Check(catalog.Count == 3, "two synthetic SHN tables imported");
    Check(catalog.Get("FixtureWeak").Targeting == new MobTargetingProfile(0, 100, 500, 20000), "targeting parameters imported from SHN");
    Check(catalog.Get("FixtureWeak").Pursuit == new MobPursuitProfile(1500, 80, 0, 1), "pursuit parameters imported from SHN");
    Check(catalog.Get("fixtureweak").Id == 10 && catalog.Get("FixtureStrong").Armour == 240, "ID join independent of row order and case insensitive lookup");
    Check(catalog.Get("FixtureWeak").Experience == 17 && catalog.Get("FixtureWeak").MaxHp == 1000, "HP and XP columns retained");
    Check(!catalog.Get("FixtureNpc").Fightable, "NPC excluded from combat");
    Check(Reject<KeyNotFoundException>(() => catalog.Get("Unknown")), "missing definition rejected");
    Check(catalog.Get("FixtureWeak").KillPermission is null,"missing permission source stays unknown");
    Dictionary<string,object?> KillRow(int index,int cheat,int mob,int user)=>new()
        {["InxName"]="fixture",["MobKillInx"]=index,["Cheat"]=cheat,["Mob"]=mob,["User"]=user};
    var permissionTable=Make("MobKillAble",["MobKillInx","Cheat","Mob","User"],
        KillRow(0,1,1,2),KillRow(1,1,0,0),KillRow(2,0,1,0));
    var permissions=MobKillPermissionCatalog.FromTable(permissionTable);
    Check(permissions.Resolve(0)==new MobKillPermission(true,true,true)&&
        permissions.Resolve(1)==new MobKillPermission(true,false,false)&&
        permissions.Resolve(2)==new MobKillPermission(false,true,false),
        "native ordinal permissions preserve independent identities and nonzero flags");
    Check(permissions.Resolve(-1)==default&&permissions.Resolve(3)==default&&
        MobKillPermissionCatalog.FromTable(Make("MobKillAble",["MobKillInx","Cheat","Mob","User"],
            KillRow(0,1,1,1))).Resolve(2)==default,"invalid and absent rows deny all");
    Check(Reject<InvalidDataException>(()=>MobKillPermissionCatalog.FromTable(Make("MobKillAble",["MobKillInx","Cheat","Mob","User"],
        KillRow(1,1,1,1),KillRow(0,1,1,1))))&&
        Reject<InvalidDataException>(()=>MobKillPermissionCatalog.FromTable(Make("MobKillAble",["MobKillInx","Cheat","Mob","User"],
        KillRow(0,1,1,256)))),"misordered rows and out-of-byte flags rejected");
    var px=new Dictionary<string,object?>(x){["MobKillInx"]=0};
    var py=new Dictionary<string,object?>(y){["MobKillInx"]=1};
    var joined=MobCatalog.FromTables(Make("MobInfo",ic,a,b),Make("MobInfoServer",[..sc,"MobKillInx"],py,px),
        killPermissions:permissions);
    Check(joined.Get("FixtureWeak") is {MobKillIndex:0,KillPermission:{User:true}}&&
        joined.Get("FixtureStrong") is {Fightable:true,MobKillIndex:1,KillPermission:{User:false}},
        "definition join distinguishes fightable from user kill permission");
    Check(Reject<InvalidDataException>(()=>MobCatalog.FromTables(Make("MobInfo",ic,a),Make("MobInfoServer",sc,x),
        killPermissions:permissions)),"present permissions require native server index");
    var host = new CatalogWorld(catalog, _ => new PhysicalAttackProfile(60, 300, 400, 400), 500);
    var w = host.World;
    w.Register(1); w.Register(2); w.Join(1, 1, new(0, 0)); w.Join(2, 2, new(0, 0));
    host.Spawn(1, 99, "FixtureWeak", new(1, 0)); host.Spawn(2, 99, "FixtureStrong", new(1, 0));
    Check(w.Mob(1, 99).Hp == 1000 && w.Mob(2, 99).Hp == 1200, "spawn uses table HP per map");
    Check(w.Attack(1, 99) == Outcome.Ok && w.Mob(1, 99).Hp == 842, "table defence reaches Emu Zone weak hit");
    Check(w.Attack(2, 99) == Outcome.Ok && w.Mob(2, 99).Hp == 1121, "table defence reaches Emu Zone strong hit");
    Check(ReferenceEquals(host.Definition(1, 99), catalog.Get("FixtureWeak")), "immutable definition shared");
    Check(Reject<ArgumentException>(() => host.Spawn(1, 100, "FixtureNpc", new(1, 0))), "cannot spawn NPC as enemy");
    Check(Reject<ArgumentException>(() => host.Spawn(1, 99, "FixtureStrong", new(1, 0))) && w.Mob(1, 99).Hp == 842, "duplicate handle rejected without mutation");
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, a), Make("MobInfoServer", sc, y))), "missing join rejected");
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, a), Make("MobInfoServer", sc, x, x))), "duplicate server ID rejected");
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, a, a), Make("MobInfoServer", sc, x))), "duplicate info ID rejected");
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, a), Make("MobInfoServer", sc, Server(10, "Wrong", 150, 120)))), "join name mismatch rejected");
    var missing = new Dictionary<string, object?>(x); missing.Remove("AC");
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, a), Make("MobInfoServer", sc, missing))), "missing defence column rejected");
    var bad = new Dictionary<string, object?>(x) { ["Con"] = uint.MaxValue };
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, a), Make("MobInfoServer", sc, bad))), "integer overflow rejected");
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, Info(10, "FixtureWeak", 0)), Make("MobInfoServer", sc, x))), "zero enemy HP rejected");
    Check(w.Player(1).Experience == 0 && w.Player(2).Experience == 0, "nonlethal hits grant no XP");
    Check(w.Mob(1, 99).ExperienceReward == 17 && w.Mob(2, 99).ExperienceReward == 31, "distinct SHN rewards reach map instances");
    for (int i = 0; i < 6; i++)
    {
        w.AdvanceActive(); w.AdvanceActive();
        if (w.Attack(1, 99) != Outcome.Ok) throw new Exception("Unexpected weak attack result");
    }
    Check(w.Mob(1, 99).Hp == 0 && w.Player(1).Experience == 17, "weak kill awards exactly its SHN XP");
    Check(w.Player(2).Experience == 0 && w.Mob(2, 99).Hp == 1121, "other map reward unaffected");
    Check(w.Attack(1, 99) == Outcome.Missing && w.Player(1).Experience == 17, "no repeated kill XP");
    for (int i = 0; i < 15; i++)
    {
        w.AdvanceActive(); w.AdvanceActive();
        if (w.Attack(2, 99) != Outcome.Ok) throw new Exception("Unexpected strong attack result");
    }
    Check(w.Mob(2, 99).Hp == 0 && w.Player(2).Experience == 31, "strong kill awards different SHN XP");
    Check(w.Transfer(1, 2, new(0, 0)) == Outcome.Ok && w.Player(1).Experience == 17, "table reward survives map transfer");
    var zero = new World();
    zero.Join(1, new(0, 0)); zero.Spawn(1, new(1, 0), 10, 0);
    Check(zero.Attack(1, 1) == Outcome.Ok && zero.Mob(1).Hp == 0 && zero.Player(1).Experience == 0, "zero reward is valid");
    Check(Reject<ArgumentException>(() => zero.Spawn(2, new(1, 0), 10, -1)) && Reject<KeyNotFoundException>(() => zero.Mob(2)), "negative reward rejected before spawn");
    var idZero = MobCatalog.FromTables(Make("MobInfo", ic, Info(0, "FixtureZeroId", 26)), Make("MobInfoServer", sc, Server(0, "FixtureZeroId", 2, 3)));
    Check(idZero.Get("FixtureZeroId").Id == 0 && idZero.Get("FixtureZeroId").Fightable, "zero definition ID valid");
    var zh = new CatalogWorld(idZero, _ => new PhysicalAttackProfile(60, 300, 400, 400), 500);
    zh.World.Register(1); zh.World.Join(1, 1, new(0, 0)); zh.Spawn(1, 1, "FixtureZeroId", new(1, 0));
    Check(zh.World.Mob(1, 1).Hp == 26, "definition ID zero does not imply instance handle zero");
    var unknown = MobCatalog.FromTables(Make("MobInfo", ic, Info(40, "FixtureUnknown", 100, 0, 32)), Make("MobInfoServer", sc, Server(40, "FixtureUnknown", 3, 4)));
    Check(unknown.Get("FixtureUnknown").TypeCode == 32 && !unknown.Get("FixtureUnknown").Fightable, "unmapped type preserved but not enabled");
    var inert = Info(50, "FixtureInert", 0, 0, 1); inert["Level"] = 0u;
    var inertCatalog = MobCatalog.FromTables(Make("MobInfo", ic, inert), Make("MobInfoServer", sc, Server(50, "FixtureInert", 0, 0, 0, 2)));
    Check(!inertCatalog.Get("FixtureInert").Fightable && inertCatalog.Get("FixtureInert").DetectCode == 2, "zero HP zero level NoBrain object retained");
    Check(Reject<InvalidDataException>(() => MobCatalog.FromTables(Make("MobInfo", ic, inert), Make("MobInfoServer", sc, Server(50, "FixtureInert", 0, 0)))), "zero HP enemy still rejected");
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"{count} SHN mob integration checks passed");
if (count != 44) throw new Exception("Unexpected check count");
