using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using FiestaLab.GmStudio.Data;
using FiestaLab.GmStudio.Shn;
using Microsoft.Data.Sqlite;






if(args.Length==3 && args[0]=="scan")
{
    string client=args[1],server=args[2];
    SourceDiscovery.ValidateRoots(client,server);
    var c=SourceDiscovery.Scan(client); var s=SourceDiscovery.Scan(server);
    if(c.Warnings.Count+s.Warnings.Count!=0 || c.ShnFiles.Count==0 || s.ShnFiles.Count==0)
        throw new Exception("Scan incomplet");
    string temp=Path.Combine(Path.GetTempPath(),"gmstudio-scan-"+Guid.NewGuid()+".sqlite");
    try
    {
        var before=c.ShnFiles.Concat(s.ShnFiles).ToDictionary(f=>f,f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
        int imports=0;
        foreach(var source in new[]{(Scan:c,Side:"Client"),(Scan:s,Side:"Serveur")})
            foreach(var file in source.Scan.ShnFiles)
            {
                var r=LocalIndex.Import(temp,file,source.Side,"NA2016");
                if(!r.Success || r.Existing) throw new Exception(r.Message);
                imports++;
            }
        var tables=LocalIndex.Tables(temp);
        if(tables.Count!=imports) throw new Exception("Import count");
        var identity=IdentityIndex.Build(tables);
        if(identity.Errors.Count>0 || !identity.Search("ShortBow",true).Hits.Any(h=>h.Source.Imported))
            throw new Exception("Identity not found");
        if(before.Any(p=>p.Value!=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p.Key)))))
            throw new Exception("Source changed");
        Console.WriteLine($"PASS root scan and import: client {c.ShnFiles.Count}, server {s.ShnFiles.Count}, indexed {tables.Count}, {identity.IndexedValues} identity values; ShortBow found; originals unchanged");
    }
    finally { SqliteConnection.ClearAllPools(); File.Delete(temp); }
    return;
}

if (args.Length == 2 && args[0] == "commands")
{
    string dbFile = args[1];
    string before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dbFile)));
    var sources = ExplorerData.Tables(dbFile);
    using var items = ExplorerData.Load(sources.Single(s => s.Name == "ItemInfo"));
    var bow = items.Rows.Cast<System.Data.DataRow>().Single(r => RelatedRecords.Field(r, "ID") == "1250");
    if (GmCommands.MakeItem(bow, 1, true) != "&makeitem 1250 1" ||
        GmCommands.MakeItem(bow, 1, false) != "&makeitem ShortBow 1") throw new Exception("ShortBow command");
    try { GmCommands.MakeItem(bow, 2, true); throw new Exception("ShortBow MaxLot ignored"); }
    catch (ArgumentException) { }
    using var maps = ExplorerData.Load(sources.Single(s => s.Name == "MapInfo"));
    var rou = maps.Rows.Cast<System.Data.DataRow>().Single(r => RelatedRecords.Field(r, "MapName") == "RouN");
    string command = GmCommands.LinkTo(RelatedRecords.Field(rou, "MapName")!,
        int.Parse(RelatedRecords.Field(rou, "RegenX")!), int.Parse(RelatedRecords.Field(rou, "RegenY")!));
    if (command != "&linkto RouN 6445 8630") throw new Exception("Raw MapInfo coordinate command");
    using var npcs = ExplorerData.Load(sources.Single(s => s.Name == "ShineNPC"));
    var james = npcs.Rows.Cast<System.Data.DataRow>().Single(r => RelatedRecords.Field(r, "MobName") == "RouSmithJames");
    if (GmCommands.LinkTo(RelatedRecords.Field(james, "Map")!, int.Parse(RelatedRecords.Field(james, "Coord-X")!),
        int.Parse(RelatedRecords.Field(james, "Coord-Y")!)) != "&linkto RouN 5645 8824") throw new Exception("NPC raw coordinate command");
    if (before != Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dbFile)))) throw new Exception("Original changed");
    Console.WriteLine("PASS 6 real command checks (syntax/raw coordinates/MaxLot/hash; no in-game execution)");
    return;
}

if (args.Length == 3 && args[0] == "relations")
{
    string db = args[1], view = args[2];
    string before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(db)));
    string beforeView = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(view)));
    var tables = ExplorerData.Tables(db);
    System.Data.DataTable Load(string name) => ExplorerData.Load(tables.Single(t => t.Name == name));
    System.Data.DataRow Row(System.Data.DataTable d, string id) => d.Rows.Cast<System.Data.DataRow>().Single(r => RelatedRecords.Field(r, "ID") == id);
    int count = 0;
    void VerifyRelation(bool success, string label) { if (!success) throw new Exception(label); count++; Console.WriteLine("PASS " + label); }
    RelatedSection Match(System.Data.DataRow row, string from, string to, System.Data.DataTable? target = null)
    {
        var rule = RelatedRecords.Rules(from).First(x => x.Target == to);
        return RelatedRecords.Match(row, rule, new(db, to, to), target ?? Load(to));
    }
    using var items = Load("ItemInfo");
    var bow = Row(items,"1250");
    VerifyRelation(RelatedRecords.Field(bow,"InxName") == "ShortBow", "ShortBow identity");
    var server = Match(bow,"ItemInfo","ItemInfoServer");
    VerifyRelation(server.Rows.Rows.Count == 1, "ShortBow server exact pair");
    VerifyRelation(Match(Row(items,"9157"),"ItemInfo","ItemInfoServer").Rows.Rows.Count == 0, "ID 9157 divergent name not merged");
    VerifyRelation(Match(bow,"ItemInfo","NPCShopSlot").Rows.Rows.Count == 4, "ShortBow four shop references");
    using var viewTable = ExplorerData.FromShn(ShnReader.ReadFile(view));
    var image = Match(bow,"ItemInfo","ItemViewInfo",viewTable);
    VerifyRelation(image.Rows.Rows.Count == 1 && RelatedRecords.Field(image.Rows.Rows[0],"IconFile") == "ItemEqu000"
        && RelatedRecords.Field(image.Rows.Rows[0],"IconIndex") == "40", "ShortBow real icon reference");
    VerifyRelation(viewTable.Rows.Count == 14999, "ItemViewInfo full SHN");
    using var mobs = Load("MobInfo");
    var slime = Row(mobs,"0");
    VerifyRelation(Match(slime,"MobInfo","MobInfoServer").Rows.Rows.Count == 1, "Slime server exact pair");
    VerifyRelation(Match(slime,"MobInfo","MobWeapon").Rows.Rows.Count == 1, "Slime attack");
    VerifyRelation(Match(slime,"MobInfo","MobDropSlot").Rows.Rows.Count == 22, "Slime 22 raw drop references");
    VerifyRelation(Match(slime,"MobInfo","MobRegen").Rows.Rows.Count == 20, "Slime 20 regen references");
    using var skills = Load("ActiveSkill");
    var skill = Row(skills,"0");
    VerifyRelation(Match(skill,"ActiveSkill","ActiveSkillInfoServer").Rows.Rows.Count == 1, "TripleHit01 server");
    var skillView = Match(skill,"ActiveSkill","ActiveSkillView");
    VerifyRelation(skillView.Rows.Rows.Count == 1 && RelatedRecords.Field(skillView.Rows.Rows[0],"IconFile") == "FighterSk00", "TripleHit01 view");
    using var passive = Load("PassiveSkill");
    VerifyRelation(Match(Row(passive,"0"),"PassiveSkill","PassiveSkillView").Rows.Rows.Count == 1, "BraveMastery01 view");
    VerifyRelation(before == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(db))) &&
        beforeView == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(view))), "source hashes unchanged");
    Console.WriteLine($"PASS {count} real relationship checks");
    return;
}

if (args.Length == 2 && args[0] == "bench")
{
    string db = args[1];
    string before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(db)));
    var sources = ExplorerData.Tables(db);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var index = IdentityIndex.Build(sources);
    double buildMs = sw.Elapsed.TotalMilliseconds;
    foreach (var error in index.Errors) Console.WriteLine("INDEX ERROR " + error);
    if (index.Errors.Count != 0) throw new Exception("Incomplete identity index");
    var item = sources.Single(x => x.Name == "ItemInfo");
    var data = ExplorerData.Load(item);
    var old = ExplorerData.Filter(data, "ShortBow", "InxName", true);
    var exactHits = index.Search("ShortBow", true).Hits;
    if (old.Rows.Count != 1 || !exactHits.Any(x => x.Source == item && x.Field == "InxName" && x.Id == "1250"))
        throw new Exception("ShortBow identity mismatch");
    var expected = data.Rows.Cast<System.Data.DataRow>().Count(r =>
        ExplorerData.Display(r["InxName"]).Contains("bow", StringComparison.OrdinalIgnoreCase));
    var indexed = index.Search("bow", false, int.MaxValue - 1).Hits.Count(x => x.Source == item && x.Field == "InxName");
    if (expected != indexed) throw new Exception("Substring mismatch");
    var filter = AdvancedQuery.Filter(data, "bow", "Name", false, [new("DemandLv", FilterOperator.LessOrEqual, "20"), new("MinWC", FilterOperator.GreaterOrEqual, "1")]);
    int manual = data.Rows.Cast<System.Data.DataRow>().Count(r => ExplorerData.Display(r["Name"]).Contains("bow", StringComparison.OrdinalIgnoreCase)
        && Convert.ToDouble(r["DemandLv"]) <= 20 && Convert.ToDouble(r["MinWC"]) >= 1);
    if (manual != filter.Rows.Count || filter.Rows.Count == 0) throw new Exception("Combined real filter mismatch");
    var detail = AdvancedQuery.Details(old.Rows[0]);
    if (detail.Rows.Count != data.Columns.Count) throw new Exception("Detail missing fields");
    double Median(Action action, int n)
    {
        for (int i = 0; i < 10; i++) action();
        var times = new double[n];
        for (int i = 0; i < n; i++)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            action();
            times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(times);
        return times[n / 2];
    }
    double exactMs = Median(() => index.Search("ShortBow", true), 101);
    double partialMs = Median(() => index.Search("bow", false), 101);
    double filterMs = Median(() => AdvancedQuery.Filter(data, "bow", "Name", false,
        [new("DemandLv", FilterOperator.LessOrEqual, "20"), new("MinWC", FilterOperator.GreaterOrEqual, "1")]), 31);
    if (before != Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(db)))) throw new Exception("Original changed");
    Console.WriteLine(FormattableString.Invariant($"PASS real catalogue: {sources.Count} sources, {index.IndexedTables} indexed tables/views, {index.IndexedValues} indexed values; build {buildMs:F2} ms, median exact {exactMs:F4} ms, partial {partialMs:F4} ms, combined filter {filterMs:F4} ms; {filter.Rows.Count} filtered rows, {detail.Rows.Count} detail fields, {indexed} partial ItemInfo matches; original unchanged"));
    return;
}

if (args.Length != 0)
{
    if (args.Length != 3 || args[0] != "real")
        throw new ArgumentException("Usage: real CATALOGUE_SQLITE ITEMINFO_SHN");
    string dbFile = args[1], shnFile = args[2];
    string dbBefore = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dbFile)));
    string shnBefore = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(shnFile)));
    string work = Path.Combine(Path.GetTempPath(), "gmstudio-real-" + Guid.NewGuid());
    Directory.CreateDirectory(work);
    try
    {
        var catalogue = ExplorerData.Load(ExplorerData.Tables(dbFile).Single(t => t.Name == "ItemInfo"));
        var shn = ShnReader.ReadFile(shnFile);
        var direct = ExplorerData.FromShn(shn);
        if (catalogue.Rows.Count != direct.Rows.Count || catalogue.Columns.Count != direct.Columns.Count - 1)
            throw new Exception("ItemInfo shape differs");
        var oldRows = catalogue.Rows.Cast<System.Data.DataRow>().ToArray();
        var newRows = direct.Rows.Cast<System.Data.DataRow>().ToArray();
        long cells = 0;
        for (int i = 0; i < oldRows.Length; i++)
            for (int j = 0; j < catalogue.Columns.Count; j++)
            {
                object left = oldRows[i][j], right = newRows[i][j + 1];
                bool equal = left is string ls && right is string rs ? ls == rs :
                    left is not string && right is not string && Convert.ToDouble(left, System.Globalization.CultureInfo.InvariantCulture) ==
                    Convert.ToDouble(right, System.Globalization.CultureInfo.InvariantCulture);
                if (!equal) throw new Exception($"Catalogue/SHN mismatch at row {i+1}, field {j+1}");
                cells++;
            }
        var result = LocalIndex.Import(Path.Combine(work, "index.sqlite"), shnFile, "Client", "NA2016");
        if (!result.Success) throw new Exception(result.Message);
        var indexed = ExplorerData.Load(LocalIndex.Tables(Path.Combine(work, "index.sqlite")).Single());
        long importedCells = 0;
        for (int i = 0; i < newRows.Length; i++)
            for (int j = 0; j < indexed.Columns.Count; j++)
            {
                object left = newRows[i][j], right = indexed.Rows[i][j];
                bool equal = left is string ls && right is string rs ? ls == rs :
                    left is not string && right is not string && Convert.ToDouble(left, System.Globalization.CultureInfo.InvariantCulture) ==
                    Convert.ToDouble(right, System.Globalization.CultureInfo.InvariantCulture);
                if (!equal) throw new Exception($"Import mismatch at row {i+1}, field {j+1}");
                importedCells++;
            }
        if (ExplorerData.Filter(catalogue, "ShortBow", "InxName", true).Rows.Count != 1 ||
            ExplorerData.Filter(indexed, "ShortBow", "c2", true).Rows.Count != 1)
            throw new Exception("ShortBow not found uniquely");
        if (dbBefore != Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dbFile))) ||
            shnBefore != Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(shnFile))))
            throw new Exception("Original file modified");
        Console.WriteLine($"PASS real ItemInfo: {newRows.Length} rows, {cells} catalogue values, {importedCells} indexed values; ShortBow found; originals unchanged");
    }
    finally { SqliteConnection.ClearAllPools(); Directory.Delete(work, true); }
    return;
}

var root = Path.Combine(Path.GetTempPath(), "gmstudio-" + Guid.NewGuid());
Directory.CreateDirectory(root);
int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; }
string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
try
{
    string db = Path.Combine(root, "catalogue.sqlite");
    using (var c = new SqliteConnection("Data Source=" + db))
    {
        c.Open(); using var q = c.CreateCommand();
        q.CommandText = "SELECT sqlite_version()";
        string sqliteVersion = Convert.ToString(q.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
        Check(Version.Parse(sqliteVersion) >= new Version(3, 50, 2), "native SQLite patched version");
        Console.WriteLine("SQLite " + sqliteVersion);
        q.CommandText = "CREATE TABLE ItemInfo(ID INTEGER, InxName TEXT, Name TEXT); INSERT INTO ItemInfo VALUES(1250,'ShortBow','Short Bow'),(1251,'LongBow','Long Bow');";
        q.ExecuteNonQuery();
    }
    SqliteConnection.ClearAllPools();
    string hash = Hash(db);
    var tables = ExplorerData.Tables(db);
    Check(tables.Count == 1, "catalogue tables");
    var data = ExplorerData.Load(tables[0]);
    Check(data.Rows.Count == 2, "catalogue rows");
    Check(ExplorerData.Filter(data, "shortbow").Rows.Count == 1, "partial case-insensitive");
    Check(ExplorerData.Filter(data, "1250", "ID", true).Rows.Count == 1, "exact ID");
    Check(ExplorerData.Filter(data, "125", "ID", true).Rows.Count == 0, "not substring");
    Check(Hash(db) == hash, "catalogue unchanged");
    var history = new ViewHistory<string>(2, 5);
    Check(history.Push("a",2) && history.Push("b",2) && history.Push("c",2) && history.Count == 2, "history bounded");
    Check(history.TryPop(out var latest) && latest == "c" && history.TryPop(out var previous) && previous == "b" && !history.TryPop(out _), "history LIFO");
    Check(!history.Push("large",6), "history weight cap");
    string pref = Path.Combine(root,"prefs","workspace.json");
    Check(WorkspaceSettings.Load(pref) == new WorkspaceSettings(), "default workspace");
    var workspace = new WorkspaceSettings(db, root, root, "Client", "test", 2);
    workspace.Save(pref);
    Check(WorkspaceSettings.Load(pref) == workspace, "workspace round trip");
    (workspace with { Catalogue = null }).Save(pref);
    Check(WorkspaceSettings.Load(pref).Catalogue is null, "workspace atomic replacement");
    var itemData = data.Copy(); itemData.Columns.Add("MaxLot", typeof(int)); itemData.Rows[0]["MaxLot"] = 20;
    Check(GmCommands.MakeItem(itemData.Rows[0], 5, true) == "&makeitem 1250 5", "GM item ID");
    Check(GmCommands.MakeItem(itemData.Rows[0], 1, false) == "&makeitem ShortBow 1", "GM InxName");
    try { GmCommands.MakeItem(itemData.Rows[0], 21, true); throw new Exception("maxlot accepted"); } catch (ArgumentException) { checks++; }
    itemData.Rows[0]["InxName"] = "1251";
    try { GmCommands.MakeItem(itemData.Rows[0], 1, false); throw new Exception("numeric name accepted"); } catch (ArgumentException) { checks++; }
    Check(GmCommands.LinkTo("RouN",4700,5748) == "&linkto RouN 4700 5748", "GM link syntax");
    try { GmCommands.LinkTo("RouN", -1, 0); throw new Exception("negative coords accepted"); } catch (ArgumentException) { checks++; }
    try { GmCommands.LinkTo("RouN other", 0, 0); throw new Exception("space accepted"); } catch (ArgumentException) { checks++; }
    Check(Hash(db) == hash, "workspace and commands leave catalogue unchanged");

    var rule = RelatedRecords.Rules("ItemInfo").Single(r => r.Target == "ItemInfoServer");
    var relatedData = data.Clone();
    relatedData.Rows.Add(1250L, "ShortBow", "matching");
    relatedData.Rows.Add(999L, "ShortBow", "wrong ID");
    relatedData.Rows.Add(1250L, "WrongName", "wrong name");
    var match = RelatedRecords.Match(data.Rows[0], rule, new(db, "ItemInfoServer", "Server"), relatedData);
    Check(match.Rows.Rows.Count == 1 && (string)match.Rows.Rows[0]["Name"] == "matching", "relation requires both keys");
    relatedData.Rows.Add(1250L, "ShortBow", "duplicate");
    Check(RelatedRecords.Match(data.Rows[0], rule, new(db, "ItemInfoServer", "Server"), relatedData).Status.StartsWith("Ambigu"), "ambiguous relation");
    Check(RelatedRecords.Rules("unknown").Count == 0, "unknown table no inferred relationship");
    var dds = new byte[128 + 16 * 8 * 8];
    void Header(int offset,uint value) => BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(offset,4),value);
    Header(0,0x20534444); Header(4,124); Header(12,32); Header(16,64); Header(76,32); Header(80,4); Header(84,0x31545844);
    for (int y=0;y<8;y++) for(int x=0;x<16;x++)
        BinaryPrimitives.WriteUInt16LittleEndian(dds.AsSpan(128+(y*16+x)*8,2),x<8?(ushort)0xf800:(ushort)0x07e0);
    Check(DdsAtlas.DecodeTile(dds,0).All(x=>x==unchecked((int)0xffff0000)), "DDS red tile");
    Check(DdsAtlas.DecodeTile(dds,1).All(x=>x==unchecked((int)0xff00ff00)), "DDS green tile");
    try { DdsAtlas.DecodeTile(dds,2); throw new Exception("DDS out of range accepted"); } catch (InvalidDataException) { checks++; }
    try { DdsAtlas.DecodeTile(dds[..^1],0); throw new Exception("DDS truncated accepted"); } catch (InvalidDataException) { checks++; }
    var alphaDds = new byte[128+64*16];
    dds.AsSpan(0,128).CopyTo(alphaDds);
    BinaryPrimitives.WriteUInt32LittleEndian(alphaDds.AsSpan(16),32);
    BinaryPrimitives.WriteUInt32LittleEndian(alphaDds.AsSpan(84),0x33545844);
    for(int blockNo=0;blockNo<64;blockNo++)
    {
        alphaDds.AsSpan(128+blockNo*16,8).Fill(0x88);
        BinaryPrimitives.WriteUInt16LittleEndian(alphaDds.AsSpan(136+blockNo*16),0xf800);
    }
    Check(DdsAtlas.DecodeTile(alphaDds,0).All(x=>x==unchecked((int)0x88ff0000)), "DXT3 explicit alpha");
    BinaryPrimitives.WriteUInt32LittleEndian(alphaDds.AsSpan(84),0x35545844);
    for(int blockNo=0;blockNo<64;blockNo++) { alphaDds.AsSpan(128+blockNo*16,8).Clear(); alphaDds[128+blockNo*16]=128; }
    Check(DdsAtlas.DecodeTile(alphaDds,0).All(x=>x==unchecked((int)0x80ff0000)), "DXT5 alpha endpoint");
    Check(AdvancedQuery.Filter(data, "bow", null, false, [new("ID", FilterOperator.GreaterOrEqual, "1251"), new("Name", FilterOperator.Contains, "Long")]).Rows.Count == 1, "combined numeric/text filters");
    Check(AdvancedQuery.Filter(data, "", null, false, [new("ID", FilterOperator.LessOrEqual, "1250"), new("Name", FilterOperator.NotEquals, "Short Bow")]).Rows.Count == 0, "combined excludes");
    try { AdvancedQuery.Filter(data, "", null, false, [new("ID", FilterOperator.GreaterOrEqual, "bad")]); throw new Exception("invalid number accepted"); } catch (ArgumentException) { checks++; }
    var card = AdvancedQuery.Details(data.Rows[0]);
    Check(card.Rows.Count == 3 && (string)card.Rows[1][1] == "ShortBow", "details all fields");
    var ids = IdentityIndex.Build(tables);
    Check(ids.Errors.Count == 0 && ids.IndexedValues == 6, "identity index");
    Check(ids.Search("shortbow", true).Hits.Count == 1, "identity exact");
    Check(ids.Search("bow", false).Hits.Count == 4, "identity substring");
    Check(ids.Search("bow", false, 1).Truncated, "identity limit");
    Check(ids.Search("1250", true).Hits.Single().InxName == "ShortBow", "identity ID");
    string client = Path.Combine(root, "client"), server = Path.Combine(root, "server");
    Directory.CreateDirectory(client); Directory.CreateDirectory(server);
    string a = Path.Combine(client, "ItemInfo.shn"), b = Path.Combine(server, "ItemInfo.shn");
    Fixture(a, "ShortBow"); Fixture(b, "OtherBow");
    string aHash = Hash(a), bHash = Hash(b);
    var shn = ExplorerData.FromShn(ShnReader.ReadFile(a));
    Check(shn.Rows.Count == 1 && ExplorerData.Filter(shn, "ShortBow").Rows.Count == 1, "direct SHN");
    string index = Path.Combine(root, "index.sqlite");
    Check(LocalIndex.Import(index, a, "Client", "NA2016").Success, "import client");
    Check(LocalIndex.Import(index, b, "Serveur", "NA2016").Success, "import server");
    Check(LocalIndex.Import(index, a, "Client", "NA2016").Existing, "dedup");
    var sources = LocalIndex.Tables(index);
    Check(sources.Count == 2, "separate variants");
    var mixed = IdentityIndex.Build(tables.Concat(sources));
    Check(mixed.Errors.Count == 0 && mixed.Search("1250", true).Hits.Count == 3, "identity distinct variants");
    Check(mixed.Search("OtherBow", true).Hits.Single().Source.Imported, "identity imported metadata");
    var first = ExplorerData.Load(sources.Single(x => x.Label.Contains("Client")));
    Check(ExplorerData.Filter(first, "ShortBow").Rows.Count == 1, "indexed client");
    Check(ExplorerData.Filter(ExplorerData.Load(sources.Single(x => x.Label.Contains("Serveur"))), "OtherBow").Rows.Count == 1, "indexed server");
    Check(sources.All(x => x.Details.Contains("SHA256")), "provenance");
    var second = ExplorerData.Load(sources.Single(x => x.Label.Contains("Serveur")));
    var comparison = ExplorerData.CompareRows(first, second, "ID", "1250");
    Check(comparison.Rows.Cast<System.Data.DataRow>().Any(r => (string)r[0] == "InxName" &&
        (string)r[1] == "ShortBow" && (string)r[2] == "OtherBow" && (string)r[3] == "Différent"), "explicit difference");
    try { ExplorerData.CompareRows(first, second, "ID", "9999"); throw new Exception("missing match accepted"); }
    catch (InvalidDataException) { checks++; }
    string bad = Path.Combine(client, "Bad.shn"); File.WriteAllBytes(bad, [1,2,3]);
    Check(!LocalIndex.Import(index, bad, "Client", "NA2016").Success, "invalid source");
    Check(LocalIndex.Tables(index).Count == 2, "failed source not imported");
    Check(!LocalIndex.Import(db, a, "Client", "NA2016").Success, "reject catalogue as index");
    Check(Hash(a) == aHash && Hash(b) == bHash && Hash(db) == hash, "originals unchanged");
    Check(LocalIndex.Discover(root).Count() == 3, "recursive discovery");
    string scanClient = Path.Combine(root,"ClientInstall"), scanServer = Path.Combine(root,"ServerInstall");
    string res = Path.Combine(scanClient,"nested","ressystem"), art = Path.Combine(scanClient,"other","Icon");
    string shine = Path.Combine(scanServer,"9Data","Shine"), mapArt=Path.Combine(scanClient,"resmap");
    foreach(string folder in new[]{res,art,shine,mapArt}) Directory.CreateDirectory(folder);
    string originalClient=Path.Combine(res,"ItemInfo.SHN"), originalServer=Path.Combine(shine,"ItemInfo.shn");
    Fixture(originalClient,"ShortBow"); Fixture(originalServer,"OtherBow");
    File.WriteAllBytes(Path.Combine(art,"ItemEqu000.dds"),dds);
    File.WriteAllText(Path.Combine(mapArt,"map.nif"),"fixture");
    SourceDiscovery.ValidateRoots(scanClient,scanServer);
    var clientScan=SourceDiscovery.Scan(scanClient); var serverScan=SourceDiscovery.Scan(scanServer);
    Check(clientScan.ShnFiles.SequenceEqual(new[]{originalClient}) && serverScan.ShnFiles.SequenceEqual(new[]{originalServer}),"root discovery side and extension");
    Check(clientScan.Folders.Any(f=>f.Path==res && f.Kind=="SHN") && serverScan.Folders.Any(f=>f.Path==shine && f.Kind=="Dossier reconnu"),"canonical folder recognition");
    Check(clientScan.Folders.Any(f=>f.Path==mapArt && f.Kind=="Autres ressources graphiques"),"other asset detection");
    Check(SourceDiscovery.ResolveAtlas("ItemEqu000",clientScan.AtlasFolders)==Path.Combine(art,"ItemEqu000.dds"),"automatic atlas discovery");
    string duplicate=Path.Combine(mapArt,"ItemEqu000.dds"); File.Copy(Path.Combine(art,"ItemEqu000.dds"),duplicate);
    var rescanned=SourceDiscovery.Scan(scanClient);
    try { SourceDiscovery.ResolveAtlas("ItemEqu000",rescanned.AtlasFolders); throw new Exception("ambiguous atlas accepted"); } catch(InvalidDataException) { checks++; }
    Check(SourceDiscovery.ResolveAtlas("ItemEqu000",rescanned.AtlasFolders,art)==Path.Combine(art,"ItemEqu000.dds"),"manual atlas override");
    try { SourceDiscovery.ValidateRoots(scanClient,res); throw new Exception("nested roots accepted"); } catch(ArgumentException) { checks++; }
    var configured=workspace with { ClientRoot=scanClient, ServerRoot=scanServer, AtlasFolders=clientScan.AtlasFolders.ToArray() };
    configured.Save(pref); var restored=WorkspaceSettings.Load(pref);
    Check(restored.ClientRoot==scanClient && restored.ServerRoot==scanServer && restored.AtlasFolders!.SequenceEqual(clientScan.AtlasFolders),"roots persistence");
    string autoIndex=Path.Combine(root,"auto.sqlite");
    var originalHash=Hash(originalClient);
    Check(LocalIndex.Import(autoIndex,clientScan.ShnFiles.Single(),"Client","NA2016").Success &&
        LocalIndex.Import(autoIndex,serverScan.ShnFiles.Single(),"Serveur","NA2016").Success &&
        LocalIndex.Tables(autoIndex).Count==2,"automatic import separates variants");
    Check(LocalIndex.Import(autoIndex,clientScan.ShnFiles.Single(),"Client","NA2016").Existing && Hash(originalClient)==originalHash,"repeat scan and original intact");

    string csv = Path.Combine(root, "export.csv");
    ExplorerData.ExportCsv(first, csv);
    Check(File.ReadAllText(csv).Contains("ShortBow"), "csv");
    try { ExplorerData.ExportCsv(first, db); throw new Exception("overwrote source"); }
    catch (IOException) { checks++; }
    Console.WriteLine($"PASS {checks} GM Studio data checks");
}
finally { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }

static void Fixture(string path, string name)
{
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream, Encoding.ASCII, true);
    w.Write(new byte[36]); w.Write(0u); w.Write(1u); w.Write(16u); w.Write(2u);
    foreach (var col in new[] { ("ID", 2u, 2u), ("InxName", 9u, 12u) })
    {
        byte[] n = new byte[48]; Encoding.ASCII.GetBytes(col.Item1).CopyTo(n,0);
        w.Write(n); w.Write(col.Item2); w.Write(col.Item3);
    }
    w.Write((ushort)16); w.Write((ushort)1250);
    byte[] value = new byte[12]; Encoding.ASCII.GetBytes(name).CopyTo(value,0); w.Write(value); w.Flush();
    var bytes = stream.ToArray(); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32,4), (uint)bytes.Length);
    File.WriteAllBytes(path, bytes);
}
