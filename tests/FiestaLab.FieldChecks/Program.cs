using FiestaLab.Content;
using FiestaLab.Core;
using Fiesta.Collab.Core.Models;
using Fiesta.Emu.Zone.Data;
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
var maps=new[]{new MapInfoEntry(9,"A","Alpha","A"),new MapInfoEntry(0,"B","Beta","B"),
    new MapInfoEntry(2,"C","Gamma","C")};
string Row(string name,string from,string to,int serial,int kq=0)
{
    var a=Enumerable.Repeat("0",53).ToArray();
    a[0]=name;a[1]=from;a[2]=to;a[3]=serial.ToString();a[4]="Test#Map";
    a[5]=kq.ToString();a[6]="256";a[7]="512";a[8]="5000";a[9]="-";a[23]=name;
    a[20]="1";a[21]="1";a[33]="";a[38]="1";a[45]="2";a[49]="";a[51]="";
    return "#Record\t"+string.Join("\t",a);
}
string fixture=string.Join("\n",new[]{
    "; comment","#Ignore\t\\o042\t; comment","#Exchange\t#\t\\x20\t; comment",
    "#Table\tFieldList\t; comment","#ColumnName\t"+FieldCatalog.FieldColumns,
    Row("A","-","-",0),Row("B","-","-",9),Row("A","00","09",10,1),
    Row("C","00","09",11,1),Row("Missing","-","-",12),
    "#Table\tGuildTournamentMap","#ColumnName\tName\t\tValue","#Record\tX\t\t1",
    "#Table\tInstanceDungeon","#ColumnName\tName","#Record\tI",
    "#Table\tTutorialMap","#ColumnName\tName","#Record\tT","#End"});
string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".txt");
try
{
    File.WriteAllText(path,fixture);
    var cat=FieldCatalog.Load(path,maps);
    Check(cat.Tables.Count==4 && cat.Fields.Count==5,"four tables parsed");
    Check(cat.Tables[0].Columns.Count==53 && cat.Tables[0].Rows[0][33]=="","blank spacers retained");
    Check(cat.Tables[1].Rows[0][1]=="","other tables preserved");
    Check(cat.Fields[0].Name=="Test Map","exchange applied to values");
    Check(cat.Fields[0].Serial==0 && cat.Fields[0].RuntimeId==1 && cat.Fields[0].Map!.Id==9,"serial zero and client ID distinct");
    Check(cat.Fields[0].XSize==256 && cat.Fields[0].YSize==512 && cat.Fields[0].ImmortalSec==5000,"raw dimensions and timer");
    Check(cat.Fields[0].CanParty==2 && cat.Fields[0].CanSkill==1,"flags preserved without boolean coercion");
    Check(cat.Fields.Count(f=>f.ClientMap=="A")==2 && cat.Ordinary.Count==2,"layered definition separate");
    Check(cat.ResolveOrdinary("a")==1 && cat.ResolveOrdinary("B")==10,"case insensitive unique ordinary binding");
    Check(cat.ResolveOrdinary("C")==null && cat.ResolveOrdinary("Missing")==null,"layered and unmatched fields excluded");
    var mt=new TableEntry{Schema=new TableSchema{TableName="MapInfo",SourceFormat="shn",Columns=[]},
        Rows=maps.Select(m=>new Dictionary<string,object?>{{"ID",m.Id},{"MapName",m.MapName},{"Name",m.Name},{"MapFolderName",m.FolderName}}).ToArray()};
    ShineTable T(string name,string[] cols,params string[][] rows)=>new(){Name=name,Columns=cols,Rows=rows};
    var npc=NpcPortalCatalog.FromTables(mt,[
        T("ShineNPC",["MobName","Map","Coord-X","Coord-Y","Direct","NPCMenu","Role","RoleArg0"],
            ["Gate","A","10","0","0","0","Gate","GoB"],["Gate","A","20","0","0","0","Gate","GoC"]),
        T("LinkTable",["argument","MapServer","MapClient","Coord-X","Coord-Y","Direct","Party"],
            ["GoB","B","B","5","6","-179","1"],["GoC","C","C","5","6","0","1"])]);
    var plan=cat.PlanPortals(npc,5,10);
    Check(plan.Portals.Count==1 && plan.Exclusions.Count==1,"only uniquely bound ordinary portal planned");
    Check(plan.Portals[0].SourceMapId==1 && plan.Portals[0].DestinationMapId==10 && !plan.Portals[0].PartyRequired,"portal uses runtime IDs and no inferred restrictions");
    Check(Reject<ArgumentException>(()=>cat.PlanPortals(npc,0,10)),"invalid host policy rejected");
    File.WriteAllText(path,fixture.Replace(Row("B","-","-",9),Row("B","-","-",0)));
    Check(Reject<InvalidDataException>(()=>FieldCatalog.Load(path,maps)),"duplicate serial rejected");
    File.WriteAllText(path,fixture.Replace("MapIDClient\tSubFrom","Other\tSubFrom"));
    Check(Reject<InvalidDataException>(()=>FieldCatalog.Load(path,maps)),"wrong schema rejected");
    File.WriteAllText(path,fixture.Replace(Row("B","-","-",9),Row("B","-","-",9)+"\t1"));
    Check(Reject<InvalidDataException>(()=>FieldCatalog.Load(path,maps)),"row width rejected");
    File.WriteAllText(path,fixture.Replace(Row("B","-","-",9),Row("B","-","-",9).Replace("\t256\t","\tbad\t")));
    Check(Reject<InvalidDataException>(()=>FieldCatalog.Load(path,maps)),"invalid number rejected");
    File.WriteAllText(path,fixture.Replace(Row("A","00","09",10,1),Row("A","-","-",10)));
    Check(FieldCatalog.Load(path,maps).ResolveOrdinary("A")==null,"ambiguous unlayered name excluded");
}
finally{File.Delete(path);}
Console.WriteLine($"{count} field catalogue checks passed");
if(count!=18)throw new Exception("Unexpected count");
if(args.Length==3)
{
    var npc=await NpcPortalCatalog.LoadAsync(args[0],args[1]);
    var fields=FieldCatalog.Load(args[2],npc.Maps);
    var plan=fields.PlanPortals(npc,100,100);
    Console.WriteLine($"REAL Fields={fields.Fields.Count} Ordinary={fields.Ordinary.Count} MissingMap={fields.Fields.Count(f=>f.Map is null)} Gates={plan.Portals.Count} GateExclusions={plan.Exclusions.Count}");
    if(fields.Fields.Count!=153 || fields.Ordinary.Count!=87 || fields.Fields.Count(f=>f.Map is null)!=2 ||
       fields.Tables.Single(t=>t.Name=="InstanceDungeon").Rows.Count!=17)
        throw new Exception("NA2016 Field reference mismatch");
}
else if(args.Length!=0)throw new ArgumentException("Provide MapInfo.shn NPC.txt Field.txt or no arguments");
