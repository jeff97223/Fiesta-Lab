using System.Globalization;
using Fiesta.Emu.Zone.Data;
using FiestaLab.Core;

namespace FiestaLab.Content;

// The original global folder contains one Roaming table per breeder group.
// A world-specific folder, when explicitly supplied, precedes the global one.
public sealed class MobRoamSource
{
    private readonly Dictionary<string,string> files=new(StringComparer.OrdinalIgnoreCase);
    public MobRoamSource(string globalFolder,string? worldFolder=null)
    {
        void Add(string folder)
        {
            if(!Directory.Exists(folder))return;
            var local=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string path in Directory.EnumerateFiles(folder))
            {
                if(!Path.GetExtension(path).Equals(".txt",StringComparison.OrdinalIgnoreCase))continue;
                if(!local.TryAdd(Path.GetFileNameWithoutExtension(path),path))
                    throw new InvalidDataException("Ambiguous roaming filename");
            }
            foreach(var pair in local)files.TryAdd(pair.Key,pair.Value);
        }
        if(worldFolder is not null)Add(worldFolder);
        Add(globalFolder);
    }
    public NativeMobRoute? Find(string group)=>files.TryGetValue(group,out var path)?Load(path):null;

    public static NativeMobRoute Load(string path)
    {
        if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException("Roaming file too large");
        var tables=ShineTable.ParseFile(path);
        var table=tables.SingleOrDefault(x=>x.Name.Equals("Roaming",StringComparison.OrdinalIgnoreCase))
            ??throw new InvalidDataException("Missing Roaming table");
        if(table.Columns.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=table.Columns.Count||
            table.Rows.Count is <3 or >32768||table.Rows.Any(row=>row.Count!=table.Columns.Count))
            throw new InvalidDataException("Invalid Roaming table");
        int N(IReadOnlyList<string> row,string name)=>int.TryParse(table.Get(row,name),NumberStyles.Integer,
            CultureInfo.InvariantCulture,out int n)?n:throw new InvalidDataException("Invalid roaming "+name);
        var points=new List<PursuitPoint>();
        bool rotate=false;
        for(int i=0;i<table.Rows.Count;i++)
        {
            var row=table.Rows[i];
            if(N(row,"ID")!=i)throw new InvalidDataException("Non-sequential roaming ID");
            int x=N(row,"X"),y=N(row,"Y");
            string code=table.Get(row,"EventIndex");
            if(i==table.Rows.Count-1)
            {
                // All 28 original NA2016 files have this sentinel.
                if(x!=0||y!=0||code is not ("return" or "rotate"))
                    throw new InvalidDataException("Unsupported roaming terminal");
                rotate=code=="rotate";
            }
            else
            {
                if(code!="-"||x is <0 or >1_000_000||y is <0 or >1_000_000)
                    throw new InvalidDataException("Unsupported roaming waypoint");
                points.Add(new(x,y));
            }
        }
        return new(points,rotate);
    }
}
