using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// The public ID, native state index (bit), and SubAbState row ID are distinct.
// Preserve the four actions, strength, and unsigned arguments as source data.
public readonly record struct AbnormalStateAction(int Index,uint Argument);
public sealed record AbnormalStateDefinition(int Id,string Name,int StateIndex,uint KeepTimeRatio,
    int KeepTimePower,int Grade,string SubState,int DispelIndex,int SubDispelIndex,int SaveType,
    string MainState,int Duplicate,IReadOnlyList<string> PartyStates,uint PartyRange,uint PartyEnchantNumber);
public sealed record AbnormalSubStateDefinition(int Id,string Name,uint Strength,int Type,int SubType,
    uint KeepTimeMs,IReadOnlyList<AbnormalStateAction> Actions);
public sealed record AbnormalStateProfile(AbnormalStateDefinition State,AbnormalSubStateDefinition SubState);

public sealed class AbnormalStateCatalog
{
    private readonly Dictionary<string,AbnormalStateDefinition> states;
    private readonly Dictionary<(string Name,uint Strength),IReadOnlyList<AbnormalSubStateDefinition>> subStates;
    public int StateCount=>states.Count;
    public int SubStateCount=>subStates.Values.Sum(rows=>rows.Count);
    public int AmbiguousSubStateCount=>subStates.Values.Count(rows=>rows.Count!=1);
    private AbnormalStateCatalog(Dictionary<string,AbnormalStateDefinition> states,
        Dictionary<(string Name,uint Strength),IReadOnlyList<AbnormalSubStateDefinition>> subStates)
    {
        this.states=states;this.subStates=subStates;
    }

    public AbnormalStateDefinition? Find(string name)=>states.GetValueOrDefault(name);
    public AbnormalStateDefinition? FindById(int id)=>states.Values.SingleOrDefault(s=>s.Id==id);
    public IReadOnlyList<AbnormalSubStateDefinition> FindSubStates(string name,uint strength)
        =>subStates.GetValueOrDefault((name.ToUpperInvariant(),strength))??Array.Empty<AbnormalSubStateDefinition>();

    // Never choose an arbitrary row when the same name/strength appears twice.
    public AbnormalStateProfile? Resolve(string name,uint strength)
    {
        if(Find(name) is not {} state) return null;
        var rows=FindSubStates(state.SubState,strength);
        return rows.Count==1 ? new(state,rows[0]) : null;
    }

    public static async Task<AbnormalStateCatalog> LoadAsync(string directory)
    {
        var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        async Task<TableEntry> Read(string name)
        {
            string path=Path.Combine(directory,name+".shn");
            if(new FileInfo(path).Length>16*1024*1024 || !parser.CanHandle(path))
                throw new InvalidDataException("Unexpected state table envelope: "+name);
            var tables=await parser.ReadAsync(path);
            if(tables.Count!=1) throw new InvalidDataException("Expected one state table: "+name);
            return tables[0];
        }
        return FromTables(await Read("AbState"),await Read("SubAbState"));
    }

    public static AbnormalStateCatalog FromTables(TableEntry main,TableEntry sub)
    {
        if(main.Schema.TableName!="AbState" || sub.Schema.TableName!="SubAbState" ||
            main.Schema.SourceFormat!="shn" || sub.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected abnormal state table identity");
        static string S(Dictionary<string,object?> row,string key)=>
            row.TryGetValue(key,out var v) && v is string text ? text :
                throw new InvalidDataException("Missing state text: "+key);
        static uint U(Dictionary<string,object?> row,string key)
        {
            if(!row.TryGetValue(key,out var v)) throw new InvalidDataException("Missing state value: "+key);
            return v switch
            {
                uint n=>n,ushort n=>n,byte n=>n,int n when n>=0=>(uint)n,
                short n when n>=0=>(uint)n,sbyte n when n>=0=>(uint)n,
                long n when n>=0 && n<=uint.MaxValue=>(uint)n,
                ulong n when n<=uint.MaxValue=>(uint)n,
                _=>throw new InvalidDataException("Invalid state value: "+key)
            };
        }
        static int N(Dictionary<string,object?> row,string key)
        {
            uint n=U(row,key);
            return n<=int.MaxValue ? (int)n : throw new InvalidDataException("Invalid state index: "+key);
        }
        var states=new Dictionary<string,AbnormalStateDefinition>(StringComparer.OrdinalIgnoreCase);
        var ids=new HashSet<int>();
        foreach(var r in main.Rows)
        {
            var name=S(r,"InxName");
            var state=new AbnormalStateDefinition(N(r,"ID"),name,N(r,"AbStataIndex"),U(r,"KeepTimeRatio"),
                N(r,"KeepTimePower"),N(r,"StateGrade"),S(r,"SubAbState"),N(r,"DispelIndex"),
                N(r,"SubDispelIndex"),N(r,"AbStateSaveType"),S(r,"MainStateInx"),N(r,"Duplicate"),
                Array.AsReadOnly(Enumerable.Range(1,5).Select(i=>S(r,"PartyState"+i)).ToArray()),
                U(r,"PartyRange"),U(r,"PartyEnchantNumber"));
            if(string.IsNullOrWhiteSpace(name)||!ids.Add(state.Id)||!states.TryAdd(name,state))
                throw new InvalidDataException("Duplicate or invalid main state: "+name);
        }
        var subs=new Dictionary<(string Name,uint Strength),List<AbnormalSubStateDefinition>>();
        foreach(var r in sub.Rows)
        {
            string name=S(r,"InxName");
            uint strength=U(r,"Strength");
            if(string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Missing substate name");
            var value=new AbnormalSubStateDefinition(N(r,"ID"),name,strength,N(r,"Type"),N(r,"SubType"),
                U(r,"KeepTime"),Array.AsReadOnly(new[]{"A","B","C","D"}.Select(k=>
                    new AbnormalStateAction(N(r,"ActionIndex"+k),U(r,"ActionArg"+k))).ToArray()));
            var key=(name.ToUpperInvariant(),strength);
            if(!subs.TryGetValue(key,out var list)) subs.Add(key,list=new());
            list.Add(value);
        }
        if(states.Count==0||subs.Count==0) throw new InvalidDataException("Empty abnormal state table");
        return new(states,subs.ToDictionary(k=>k.Key,v=>(IReadOnlyList<AbnormalSubStateDefinition>)v.Value.AsReadOnly()));
    }
}
