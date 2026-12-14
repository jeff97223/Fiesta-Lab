using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

public enum AbnormalStateSaveReason { Link, Death, Logoff }
public readonly record struct AbnormalStateSavePolicy(bool Link,bool Death,bool Logoff)
{
    public bool Keeps(AbnormalStateSaveReason reason)=>reason switch
    {
        AbnormalStateSaveReason.Link=>Link,
        AbnormalStateSaveReason.Death=>Death,
        AbnormalStateSaveReason.Logoff=>Logoff,
        _=>throw new ArgumentOutOfRangeException(nameof(reason))
    };
}

// AbStateSaveType is a foreign key, not a set of flag bits.
public sealed class AbnormalStateSavePolicies
{
    private readonly Dictionary<int,AbnormalStateSavePolicy> policies;
    private AbnormalStateSavePolicies(Dictionary<int,AbnormalStateSavePolicy> policies)
        =>this.policies=policies;
    public int Count=>policies.Count;
    public AbnormalStateSavePolicy? Find(int saveType)
        =>policies.TryGetValue(saveType,out var policy)?policy:null;

    public static async Task<AbnormalStateSavePolicies> LoadAsync(string directory)
    {
        string path=Path.Combine(directory,"AbStateSaveTypeInfo.shn");
        var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        if(new FileInfo(path).Length>1024*1024 || !parser.CanHandle(path))
            throw new InvalidDataException("Unexpected abnormal state save table envelope");
        var tables=await parser.ReadAsync(path);
        if(tables.Count!=1) throw new InvalidDataException("Expected one abnormal state save table");
        return FromTable(tables[0]);
    }

    public static AbnormalStateSavePolicies FromTable(TableEntry table)
    {
        if(table.Schema.TableName!="AbStateSaveTypeInfo" || table.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected abnormal state save table identity");
        var result=new Dictionary<int,AbnormalStateSavePolicy>();
        foreach(var row in table.Rows)
        {
            int id=MobCatalog.Number(row,"AbStateSaveType");
            bool Flag(string key)=>MobCatalog.Number(row,key) switch
            {
                0=>false,1=>true,_=>throw new InvalidDataException("Invalid state save flag: "+key)
            };
            var value=new AbnormalStateSavePolicy(Flag("IsSaveLink"),Flag("IsSaveDie"),Flag("IsSaveLogoff"));
            if(id<0 || !result.TryAdd(id,value))
                throw new InvalidDataException("Invalid or duplicate abnormal state save type");
        }
        if(result.Count==0) throw new InvalidDataException("Empty abnormal state save table");
        return new(result);
    }
}
