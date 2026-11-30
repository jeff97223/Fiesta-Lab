using FiestaLab.Core;
using FiestaLab.Content;
using Fiesta.Collab.Core.Models;
using Fiesta.Emu.Zone.Data;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

int count=0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name);count++;
}
bool Reject<T>(Action a) where T:Exception
{
    try{a();return false;}catch(T){return true;}
}
ColumnDefinition C(string name,int type,int size)=>new(){Name=name,Type=type==9?ColumnType.String:ColumnType.UInt16,Length=size,SourceTypeCode=type};
Dictionary<string,object?> Row(ushort id,string name)=>new(){["ID"]=id,["MapName"]=name,["Name"]=name,["MapFolderName"]=name};
var mt=new TableEntry{Schema=new TableSchema{TableName="MapInfo",SourceFormat="shn",
    Columns=[C("ID",2,2),C("MapName",9,12),C("Name",9,32),C("MapFolderName",9,12)],
    Metadata=new(){["cryptHeader"]=Convert.ToBase64String(new byte[32]),["header"]=808478052u}},
    Rows=[Row(0,"A"),Row(1,"B"),Row(2,"C")]};
var root=Path.Combine(Path.GetTempPath(),"fiesta-npc-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
    string np=Path.Combine(root,"NPC.txt"),mp=Path.Combine(root,"MapInfo.shn");
    var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
    await parser.WriteAsync(mp,[mt]);
    string fixture=string.Join("\n",new[]{
        "#exchange\t#\t\\x20","#delimiter\t\\x20",
        "#Table ShineNPC","#ColumnName MobName Map Coord-X Coord-Y Direct NPCMenu Role RoleArg0",
        "#Table LinkTable","#ColumnName argument MapServer MapClient Coord-X Coord-Y Direct Party",
        "#recordin ShineNPC TestGate A 10 0 -62 0 Gate GoB",
        "#recordin ShineNPC TestGate A 20 0 0 0 Gate Amb",
        "#recordin ShineNPC TestGate A 30 0 0 0 Gate Missing",
        "#recordin ShineNPC TestGate A 40 0 0 0 IDGate GoB",
        "#recordin ShineNPC TestGate A 50 0 0 0 Gate BadMap",
        "#recordin ShineNPC TestGate A 60 0 0 0 Gate Same",
        "#recordin ShineNPC TestNPC A 70 0 0 1 Merchant Shop",
        "#recordin LinkTable GoB B B 5 6 -179 1",
        "#recordin LinkTable Amb B B 1 2 0 1",
        "#recordin LinkTable Amb C C 3 4 90 0",
        "#recordin LinkTable BadMap Z B 5 6 0 1",
        "#recordin LinkTable Same A A 0 0 0 1","#End"});
    File.WriteAllText(np,fixture);
    var cat=await NpcPortalCatalog.LoadAsync(mp,np);
    Check(cat.Maps.Count==3 && cat.Maps[0].Id==0,"SHN round trip accepts map data ID zero");
    Check(cat.Npcs.Count==7 && cat.Links.Count==5,"interleaved recordin tables");
    Check(cat.Gates.Count==1 && cat.Exclusions.Count==5,"ordinary unique gate and explicit exclusions");
    var gate=cat.Gates.Single();
    Check(gate.Npc.Direct==-62 && gate.Link.Direct==-179 && gate.Link.Party==1,"raw orientation and Party preserved");
    Check(cat.Exclusions.Any(e=>e.Reason=="Ambiguous link"),"duplicate links not silently selected");
    Check(cat.Exclusions.Any(e=>e.Reason=="Missing link"),"missing destination reported");
    Check(cat.Exclusions.Any(e=>e.Reason=="Special gate role"),"instance gate not treated as ordinary");
    Check(cat.Exclusions.Any(e=>e.Reason=="Unknown MapInfo name"),"unknown map reported");
    Check(cat.Exclusions.Any(e=>e.Reason=="Same map link"),"same map not treated as cross-map");
    Check(cat.Npcs.Any(n=>n.Role=="Merchant"),"ordinary NPC retained");
    int? Bind(string name)=>name=="A"?101:name=="B"?205:null;
    var p=cat.Bind(gate,Bind,5,10);
    Check(p.SourceMapId==101 && p.DestinationMapId==205 && p.Arrival==new PursuitPoint(5,6),"explicit server map binding");
    Check(p.FromLevel==0 && !p.PartyRequired,"no guessed access restriction from raw columns");
    Check(cat.Bind(gate,Bind,5,10,20,true).PartyRequired,"explicit host access policy retained");
    Check(Reject<ArgumentException>(()=>cat.Bind(gate,_=>null,5,10)),"unresolved server IDs refused");
    Check(Reject<ArgumentException>(()=>cat.Bind(gate,_=>1,5,10)),"aliased runtime maps refused");
    Check(Reject<ArgumentException>(()=>cat.Bind(gate,Bind,0,10)),"invalid interaction radius refused");
    File.WriteAllText(np,fixture.Replace("Direct Party","FromLevel Party"));
    Check(Reject<InvalidDataException>(()=>NpcPortalCatalog.FromTables(mt,ShineTable.ParseFile(np))),"wrong historical schema rejected");
    File.WriteAllText(np,fixture.Replace("5 6 -179 1","5 6 bad 1"));
    Check(Reject<InvalidDataException>(()=>NpcPortalCatalog.FromTables(mt,ShineTable.ParseFile(np))),"invalid direction rejected");
    File.WriteAllText(np,fixture.Replace("5 6 -179 1","1000001 6 -179 1"));
    Check(Reject<InvalidDataException>(()=>NpcPortalCatalog.FromTables(mt,ShineTable.ParseFile(np))),"invalid coordinate rejected");
    File.WriteAllText(np,fixture);
    var duplicate=new TableEntry{Schema=mt.Schema,Rows=[Row(0,"A"),Row(0,"B")]};
    Check(Reject<InvalidDataException>(()=>NpcPortalCatalog.FromTables(duplicate,ShineTable.ParseFile(np))),"duplicate map ID rejected");
    var duplicateName=new TableEntry{Schema=mt.Schema,Rows=[Row(0,"A"),Row(1,"a")]};
    Check(Reject<InvalidDataException>(()=>NpcPortalCatalog.FromTables(duplicateName,ShineTable.ParseFile(np))),"duplicate map name rejected");
}
finally{Directory.Delete(root,true);}
Console.WriteLine($"{count} NPC portal catalogue checks passed");
if(count!=21)throw new Exception("Unexpected check count");
if(args.Length==2)
{
    var real=await NpcPortalCatalog.LoadAsync(args[0],args[1]);
    Console.WriteLine($"REAL Maps={real.Maps.Count} Npcs={real.Npcs.Count} Links={real.Links.Count} Gates={real.Gates.Count} Excluded={real.Exclusions.Count}");
    if(real.Maps.Count!=138 || real.Npcs.Count!=530 || real.Links.Count!=233 || real.Gates.Count!=196 || real.Exclusions.Count!=21)
        throw new Exception("NA2016 reference count mismatch");
}
else if(args.Length!=0)throw new ArgumentException("Supply MapInfo.shn and NPC.txt or no arguments");
