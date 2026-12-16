using System.Globalization;
using System.Text;
using FiestaLab.Core;

namespace FiestaLab.Content;

// Field.txt has meaningful positional blank spacer columns and inline header comments.
// The general ShineTable reader drops empty cells, so this narrow reader preserves them.
public sealed record FieldTable(string Name,IReadOnlyList<string> Columns,IReadOnlyList<IReadOnlyList<string>> Rows);
public sealed record FieldDefinition(int Serial,string ClientMap,string SubFrom,string SubTo,
    string Name,int Kq,int XSize,int YSize,int ImmortalSec,string RegenCity,
    int LinkIn,int LinkOut,int SystemMap,int CanSkill,int CanParty,MapInfoEntry? Map)
{
    // No duel/guild/party/free-PK engine is present in P1. Only neutral
    // ordinary field policy enables friendly peer casts; self is separate.
    public bool AllowsFriendlySkills {get;init;}
    public int CanItem {get;init;}
    public int CanStone {get;init;}
    public int CanRide {get;init;}
    public bool AllowsSoulStone=>CanItem!=0 && CanStone!=0;
    public bool Unlayered => SubFrom=="-" && SubTo=="-";
    // Positive process-local ID. Never send this as an original protocol ID.
    public int RuntimeId => checked(Serial+1);
}
public sealed record FieldGateExclusion(int RowId,string Reason);
public sealed record FieldPortalPlan(IReadOnlyList<CombatPortal> Portals,IReadOnlyList<FieldGateExclusion> Exclusions);

public sealed class FieldCatalog
{
    public const string FieldColumns = "MapIDClient\tSubFrom\tSubTo\tSerial\tMapName\tKQ\txsize\tysize\timmortalsec\tScriptName\tItemDropByKilled\tPker\tEnemyGuild\tParty\tMonster\tSummoned\tIsPKKQ\tIsFreePK\tIsPartyBattle\tNameHide\tLinkIN\tLinkOut\tSystemMap\tRegenCity\tRegenXA\tRegenYA\tRegenXB\tRegenYB\tRegenXC\tRegenYC\tRegenXD\tRegenYD\tRegenSpot\t\tCanRestart\tCanTrade\tCanMiniHouse\tCanItem\tCanSkill\tChat\tShout\tCanBooth\tCanProduce\tCanRide\tCanStone\tCanParty\tExpLostAtDeadByMob\tExpLostAtDeadByPly\tUsrSubLayer\t\tCheckSum\t\tFiesta";
    public IReadOnlyList<FieldTable> Tables {get;}
    public IReadOnlyList<FieldDefinition> Fields {get;}
    public IReadOnlyList<FieldDefinition> Ordinary {get;}
    private readonly Dictionary<string,int> ordinaryIds;

    private FieldCatalog(FieldTable[] tables,FieldDefinition[] fields)
    {
        Tables=Array.AsReadOnly(tables);Fields=Array.AsReadOnly(fields);
        // Do not guess how to bind layered or ambiguous variants.
        var ordinary=fields.Where(f=>f.Unlayered && f.Kq==0 && f.Map!=null)
            .GroupBy(f=>f.ClientMap,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1)
            .Select(g=>g.Single()).ToArray();
        Ordinary=Array.AsReadOnly(ordinary);
        ordinaryIds=ordinary.ToDictionary(f=>f.ClientMap,f=>f.RuntimeId,StringComparer.OrdinalIgnoreCase);
    }

    // Reviewed local original, no hostile-file parser guarantee.
    public static FieldCatalog Load(string path,IReadOnlyList<MapInfoEntry> maps)
    {
        if(new FileInfo(path).Length>16*1024*1024)throw new InvalidDataException("Field file too large");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var enc=Encoding.GetEncoding(949,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        var tables=new List<FieldTable>();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? table=null;string[]? cols=null;
        var rows=new List<IReadOnlyList<string>>();
        bool hashIsSpace=false;
        void Finish()
        {
            if(table is null)return;
            if(cols is null)throw new InvalidDataException("Missing columns for "+table);
            tables.Add(new(table,Array.AsReadOnly(cols),Array.AsReadOnly(rows.ToArray())));
            table=null;cols=null;rows.Clear();
        }
        foreach(string raw in File.ReadLines(path,enc))
        {
            // The observed NA2016 record lines have no inline comments; headers do.
            string line=raw.Split(';',2)[0].TrimEnd();
            if(string.IsNullOrWhiteSpace(line))continue;
            var parts=line.Split('\t').Select(s=>s.Trim()).ToArray();
            switch(parts[0].ToLowerInvariant())
            {
                case "#ignore":
                    if(parts.Length!=2 || parts[1]!="\\o042")throw new InvalidDataException("Unexpected ignore directive");
                    break;
                case "#exchange":
                    if(parts.Length!=3 || parts[1]!="#" || parts[2]!="\\x20")
                        throw new InvalidDataException("Unexpected exchange directive");
                    hashIsSpace=true;break;
                case "#table":
                    Finish();
                    if(parts.Length!=2 || string.IsNullOrWhiteSpace(parts[1]) || !names.Add(parts[1]))
                        throw new InvalidDataException("Invalid or duplicate table");
                    table=parts[1];break;
                case "#columntype": break; // raw values retained as strings
                case "#columnname":
                    if(table is null || cols is not null || parts.Length<2)
                        throw new InvalidDataException("Invalid column declaration");
                    cols=parts[1..];break;
                case "#record":
                    if(table is null || cols is null || parts.Length!=cols.Length+1)
                        throw new InvalidDataException("Wrong Field record width");
                    rows.Add(Array.AsReadOnly(parts[1..].Select(v=>hashIsSpace?v.Replace('#',' '):v).ToArray()));
                    break;
                case "#end": Finish();break;
                default: throw new InvalidDataException("Unsupported Field directive: "+parts[0]);
            }
        }
        Finish();
        var ft=tables.SingleOrDefault(t=>t.Name.Equals("FieldList",StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Missing FieldList");
        if(!ft.Columns.SequenceEqual(FieldColumns.Split('\t'),StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected FieldList schema");
        if(tables.Count!=4 || !new[]{"GuildTournamentMap","InstanceDungeon","TutorialMap"}.All(names.Contains))
            throw new InvalidDataException("Unexpected Field tables");
        var byName=maps.ToDictionary(m=>m.MapName,StringComparer.OrdinalIgnoreCase);
        var serials=new HashSet<int>();
        int N(IReadOnlyList<string> r,int i)=>int.TryParse(r[i],NumberStyles.Integer,CultureInfo.InvariantCulture,out int value) && value>=0
            ? value:throw new InvalidDataException("Invalid Field value "+ft.Columns[i]);
        var definitions=ft.Rows.Select(r=>
        {
            int serial=N(r,3),x=N(r,6),y=N(r,7);
            if(serial>255 || !serials.Add(serial) || x==0 || y==0 || string.IsNullOrWhiteSpace(r[0]) ||
                string.IsNullOrWhiteSpace(r[1]) || string.IsNullOrWhiteSpace(r[2]) ||
                r[33]!="" || r[49]!="" || r[51]!="")throw new InvalidDataException("Invalid Field identity or spacers");
            byName.TryGetValue(r[0],out var map);
            return new FieldDefinition(serial,r[0],r[1],r[2],r[4],N(r,5),x,y,N(r,8),r[23],
                N(r,20),N(r,21),N(r,22),N(r,38),N(r,45),map){CanItem=N(r,37),CanStone=N(r,44),CanRide=N(r,43),AllowsFriendlySkills=N(r,38)!=0&&N(r,11)<=1&&N(r,12)==0&&N(r,13)==0&&N(r,16)==0&&N(r,17)==0&&N(r,18)==0};
        }).ToArray();
        if(definitions.Length==0)throw new InvalidDataException("No fields");
        return new(tables.ToArray(),definitions);
    }

    public int? ResolveOrdinary(string name)=>ordinaryIds.TryGetValue(name,out int id)?id:null;

    // Ordinary maps with a single configured first regeneration point.
    // FieldList is authoritative for this P1 selection; other spawn schemes
    // are not interpreted as if they were the same.
    public (int MapId, PursuitPoint Position)? OrdinaryRevivePoint(int sourceMapId)
    {
        var source=Ordinary.SingleOrDefault(f=>f.RuntimeId==sourceMapId);
        if(source is null || ResolveOrdinary(source.RegenCity) is not int destination) return null;
        var field=Ordinary.Single(f=>f.RuntimeId==destination);
        var table=Tables.Single(t=>t.Name.Equals("FieldList",StringComparison.OrdinalIgnoreCase));
        var row=table.Rows.Single(r=>r[0].Equals(field.ClientMap,StringComparison.OrdinalIgnoreCase) &&
            r[1]=="-" && r[2]=="-" && int.TryParse(r[3],out int serial) && serial==field.Serial);
        if(!int.TryParse(row[32],NumberStyles.Integer,CultureInfo.InvariantCulture,out int spot) || spot!=1 ||
           !int.TryParse(row[24],NumberStyles.Integer,CultureInfo.InvariantCulture,out int x) ||
           !int.TryParse(row[25],NumberStyles.Integer,CultureInfo.InvariantCulture,out int y) ||
           x<0 || y<0 || x>1_000_000 || y>1_000_000 || (x==0 && y==0)) return null;
        return (destination,new PursuitPoint(x,y));
    }

    // Build only; host registers maps and explicitly chooses interaction radius/time.
    // Do not infer access policy from raw LinkIN/LinkOut, Party or other flags.
    public FieldPortalPlan PlanPortals(NpcPortalCatalog npc,int radius,int window)
    {
        if(radius is <=0 or >1_000_000 || window<=0)throw new ArgumentException("Invalid portal policy");
        var portals=new List<CombatPortal>();var exclusions=new List<FieldGateExclusion>();
        foreach(var gate in npc.Gates)
        {
            if(ResolveOrdinary(gate.Npc.Map) is not int source || ResolveOrdinary(gate.Link.ServerMap) is not int dest || source==dest)
            {
                exclusions.Add(new(gate.Npc.RowId,"No unique ordinary field binding"));continue;
            }
            portals.Add(npc.Bind(gate,ResolveOrdinary,radius,window));
        }
        return new(portals.AsReadOnly(),exclusions.AsReadOnly());
    }
}
