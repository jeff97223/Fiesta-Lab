using System.Globalization;
using Fiesta.Emu.Zone.Data;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;
using FiestaLab.Core;

namespace FiestaLab.Content;

// MapInfo ID is a client data ID, not a server map ID. Preserve the raw names.
public sealed record MapInfoEntry(int Id,string MapName,string Name,string FolderName);
public sealed record NpcPlacement(int RowId,string MobName,string Map,PursuitPoint Position,
    int Direct,int Menu,string Role,string Argument);
public sealed record NpcLink(string Argument,string ServerMap,string ClientMap,
    PursuitPoint Arrival,int Direct,int Party);
public sealed record ResolvedGate(NpcPlacement Npc,NpcLink Link);
public sealed record GateExclusion(NpcPlacement Npc,string Reason);

public sealed class NpcPortalCatalog
{
    public IReadOnlyList<MapInfoEntry> Maps {get;}
    public IReadOnlyList<NpcPlacement> Npcs {get;}
    public IReadOnlyList<NpcLink> Links {get;}
    public IReadOnlyList<ResolvedGate> Gates {get;}
    public IReadOnlyList<GateExclusion> Exclusions {get;}
    private NpcPortalCatalog(MapInfoEntry[] maps,NpcPlacement[] npcs,NpcLink[] links,
        List<ResolvedGate> gates,List<GateExclusion> excluded)
    {
        Maps=Array.AsReadOnly(maps);Npcs=Array.AsReadOnly(npcs);
        Links=Array.AsReadOnly(links);Gates=gates.AsReadOnly();Exclusions=excluded.AsReadOnly();
    }

    // Reviewed local inputs only, not an untrusted upload parser.
    public static async Task<NpcPortalCatalog> LoadAsync(string mapInfoPath,string npcPath)
    {
        var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        if(new FileInfo(mapInfoPath).Length>16*1024*1024 || !parser.CanHandle(mapInfoPath) ||
           new FileInfo(npcPath).Length>16*1024*1024)throw new InvalidDataException("Unexpected data envelope");
        var tables=await parser.ReadAsync(mapInfoPath);
        if(tables.Count!=1)throw new InvalidDataException("Expected one MapInfo table");
        return FromTables(tables[0],ShineTable.ParseFile(npcPath));
    }

    public static NpcPortalCatalog FromTables(TableEntry mapInfo,IReadOnlyList<ShineTable> txt)
    {
        if(mapInfo.Schema.TableName!="MapInfo" || mapInfo.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Wrong MapInfo table identity");
        string S(Dictionary<string,object?> row,string key) =>
            row.TryGetValue(key,out var v) && v is string s && !string.IsNullOrWhiteSpace(s)
            ? s : throw new InvalidDataException("Missing map field "+key);
        var maps=mapInfo.Rows.Select(r=>new MapInfoEntry(MobCatalog.Number(r,"ID"),
            S(r,"MapName"),S(r,"Name"),S(r,"MapFolderName"))).ToArray();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids=new HashSet<int>();
        if(maps.Length==0 || maps.Any(m=>m.Id<0 || !ids.Add(m.Id) || !names.Add(m.MapName)))
            throw new InvalidDataException("Duplicate or invalid MapInfo identity");
        ShineTable T(string name,string[] columns)
        {
            var t=txt.SingleOrDefault(t=>t.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("Missing table "+name);
            if(!t.Columns.SequenceEqual(columns,StringComparer.OrdinalIgnoreCase) ||
               t.Rows.Any(r=>r.Count!=columns.Length || r.Any(string.IsNullOrWhiteSpace)))
                throw new InvalidDataException("Unexpected schema or row in "+name);
            return t;
        }
        int N(string s)=>int.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)
            ? n : throw new InvalidDataException("Invalid NPC numeric field");
        PursuitPoint Point(string x,string y)
        {
            var p=new PursuitPoint(N(x),N(y));
            if(p.X is < -1_000_000 or > 1_000_000 || p.Y is < -1_000_000 or > 1_000_000)
                throw new InvalidDataException("Coordinate outside prototype bounds");
            return p;
        }
        var nt=T("ShineNPC",["MobName","Map","Coord-X","Coord-Y","Direct","NPCMenu","Role","RoleArg0"]);
        var lt=T("LinkTable",["argument","MapServer","MapClient","Coord-X","Coord-Y","Direct","Party"]);
        var npcs=nt.Rows.Select((r,i)=>new NpcPlacement(i+1,r[0],r[1],Point(r[2],r[3]),
            N(r[4]),N(r[5]),r[6],r[7])).ToArray();
        var links=lt.Rows.Select(r=>new NpcLink(r[0],r[1],r[2],Point(r[3],r[4]),N(r[5]),N(r[6]))).ToArray();
        var byArg=links.ToLookup(l=>l.Argument,StringComparer.OrdinalIgnoreCase);
        var gates=new List<ResolvedGate>();var excluded=new List<GateExclusion>();
        foreach(var npc in npcs)
        {
            if(!npc.Role.Equals("Gate",StringComparison.OrdinalIgnoreCase))
            {
                if(npc.Role.EndsWith("Gate",StringComparison.OrdinalIgnoreCase))
                    excluded.Add(new(npc,"Special gate role"));
                continue;
            }
            var candidates=byArg[npc.Argument].ToArray();
            if(candidates.Length!=1)
            {
                excluded.Add(new(npc,candidates.Length==0?"Missing link":"Ambiguous link"));
                continue;
            }
            var link=candidates[0];
            if(!names.Contains(npc.Map) || !names.Contains(link.ServerMap) || !names.Contains(link.ClientMap))
            {
                excluded.Add(new(npc,"Unknown MapInfo name"));continue;
            }
            if(npc.Map.Equals(link.ServerMap,StringComparison.OrdinalIgnoreCase))
            {
                excluded.Add(new(npc,"Same map link"));continue;
            }
            gates.Add(new(npc,link));
        }
        return new(maps,npcs,links,gates,excluded);
    }

    // Explicit trusted host map binding and policy. No inferred Party/level rule.
    // No client handle allocation here: RowId is a temporary catalogue ID.
    public CombatPortal Bind(ResolvedGate gate,Func<string,int?> serverMapId,int radius,int window,
        int minimumLevel=0,bool partyRequired=false)
    {
        ArgumentNullException.ThrowIfNull(serverMapId);
        if(!Gates.Contains(gate))throw new ArgumentException("Gate not in resolved catalogue");
        if(serverMapId(gate.Npc.Map) is not int source || serverMapId(gate.Link.ServerMap) is not int dest)
            throw new ArgumentException("Unresolved server map ID");
        var portal=new CombatPortal(gate.Npc.RowId,source,gate.Npc.Position,dest,gate.Link.Arrival,
            radius,window,minimumLevel,partyRequired);
        portal.Validate();
        return portal;
    }
}
