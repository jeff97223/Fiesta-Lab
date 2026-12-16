using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// The original legacy Ride and independent Mover entities use distinct
// speed formulas. This catalogue is the speed authority for both, not a
// substitute for summoning, boarding, hunger, occupancy or item ownership.
public sealed record RidingMovementDefinition(int Handle,string ItemIndex,ushort WalkPermille,ushort RunPermille)
{
    public ClassicRidingRules? Classic {get;init;}
}
public sealed record MoverMovementDefinition(int Id,string Index,ushort WalkPermille,ushort RunPermille);

public sealed class MountMovementCatalog
{
    private readonly Dictionary<string,RidingMovementDefinition> rides;
    private readonly Dictionary<string,MoverMovementDefinition> movers;
    private readonly ushort[] upgradeBonuses;
    private readonly RidingGradeTiming[] gradeTiming;
    private readonly RidingGradeEffect[] gradeEffects;
    private MountMovementCatalog(Dictionary<string,RidingMovementDefinition> rides,
        Dictionary<string,MoverMovementDefinition> movers,ushort[] upgradeBonuses,RidingGradeTiming[] gradeTiming,RidingGradeEffect[] gradeEffects)
    {this.rides=rides;this.movers=movers;this.upgradeBonuses=upgradeBonuses;this.gradeTiming=gradeTiming;this.gradeEffects=gradeEffects;}

    public int RidingCount=>rides.Count;
    public int MoverCount=>movers.Count;
    public int GradeCount=>upgradeBonuses.Length;
    public IReadOnlyList<RidingMovementDefinition> ClassicRides=>rides.Values.Where(r=>r.Classic is not null).ToArray();
    public RidingGradeTiming Timing(byte grade)=>grade<gradeTiming.Length?gradeTiming[grade]:default;
    public RidingGradeEffect GradeEffect(byte grade)=>grade<gradeEffects.Length?gradeEffects[grade]:default;
    public RidingMovementDefinition? Riding(string index)=>rides.GetValueOrDefault(index);
    public MoverMovementDefinition? Mover(string index)=>movers.GetValueOrDefault(index);
    public ushort UpgradeBonus(byte grade)=>grade<upgradeBonuses.Length?upgradeBonuses[grade]:(ushort)0;

    // Zone.c 75938–75949 and 276858–276923: legacy Ride adds the
    // grade RunSpeed field to both factors; character walk is a byte.
    public CharacterMovementSpeed? RidingSpeed(string itemIndex,byte grade,CharacterMovementSpeed characterBase)
    {
        if(Riding(itemIndex) is not {} ride)return null;
        int bonus=UpgradeBonus(grade);
        long walk=(long)characterBase.Walk*(ride.WalkPermille+bonus)/1000;
        long run=(long)characterBase.Run*(ride.RunPermille+bonus)/1000;
        return new((ushort)(walk&255),SignedSpeed(run));
    }

    // Zone.c 281650–281748: Mover adds the grade and master's modifier
    // (relative to 1000), then applies its own independent movement rate.
    public CharacterMovementSpeed? MoverSpeed(string index,byte grade,CharacterMovementSpeed characterBase,
        int masterPermille=1000,int moverPermille=1000)
    {
        if(Mover(index) is not {} mover)return null;
        if(masterPermille<0||moverPermille<0)throw new ArgumentOutOfRangeException(nameof(masterPermille));
        long adjustment=(long)UpgradeBonus(grade)+masterPermille-1000;
        ushort Effective(ushort basis,ushort factor)=>
            SignedSpeed((long)SignedSpeed(basis*Math.Max(0,factor+adjustment)/1000)*moverPermille/1000);
        return new(Effective(characterBase.Walk,mover.WalkPermille),Effective(characterBase.Run,mover.RunPermille));
    }

    private static ushort SignedSpeed(long n)=>(ushort)Math.Clamp(n,0L,short.MaxValue);
    private static string Key(Dictionary<string,object?> row,string column)=>
        row.TryGetValue(column,out var raw)&&raw is string value&&!string.IsNullOrWhiteSpace(value)?value:
            throw new InvalidDataException("Missing mount index "+column);
    private static ushort Word(Dictionary<string,object?> row,string column)
    {
        int value=MobCatalog.Number(row,column);
        return value is >=0 and <=ushort.MaxValue?(ushort)value:
            throw new InvalidDataException("Invalid mount word "+column);
    }

    // The exported headers use InitHgauge; accept capitalization only,
    // never substitute a guessed numeric field.
    private static string? Column(Dictionary<string,object?> row,string name)=>
        row.Keys.SingleOrDefault(k=>k.Equals(name,StringComparison.OrdinalIgnoreCase));
    private static ClassicRidingRules? Classic(Dictionary<string,object?> row)
    {
        string[] fields=["UseTime","FeedType","FeedGauge","HGauge","InitHgauge","Tick","UGauge","CastingTime","CoolTime"];
        var cols=fields.Select(f=>Column(row,f)).ToArray();
        if(cols.All(c=>c is null))return null; // older speed-only isolated fixtures
        if(cols.Any(c=>c is null))throw new InvalidDataException("Incomplete legacy Riding lifecycle fields");
        var rules=new ClassicRidingRules(Word(row,cols[0]!),Key(row,cols[1]!),Word(row,cols[2]!),
            Word(row,cols[3]!),Word(row,cols[4]!),Word(row,cols[5]!),Word(row,cols[6]!),
            Word(row,cols[7]!),MobCatalog.Number(row,cols[8]!));
        if(!rules.IsValid)throw new InvalidDataException("Invalid legacy Riding lifecycle");
        return rules;
    }
    public static MountMovementCatalog FromTables(TableEntry? riding,TableEntry? mover,TableEntry? upgrades,TableEntry? grades)
    {
        var rides=new Dictionary<string,RidingMovementDefinition>(StringComparer.OrdinalIgnoreCase);
        var movers=new Dictionary<string,MoverMovementDefinition>(StringComparer.OrdinalIgnoreCase);
        var handles=new HashSet<int>();var ids=new HashSet<int>();
        if(riding is not null)
        {
            if(riding.Schema.TableName!="Riding")throw new InvalidDataException("Unexpected Riding table");
            foreach(var row in riding.Rows)
            {
                int handle=Word(row,"Handle");string index=Key(row,"ItemID");
                if(!handles.Add(handle)||!rides.TryAdd(index,new(handle,index,Word(row,"FootSpeed"),Word(row,"RunSpeed")){Classic=Classic(row)}))
                    throw new InvalidDataException("Duplicate Riding definition");
            }
        }
        if(mover is not null)
        {
            if(mover.Schema.TableName!="MoverMain")throw new InvalidDataException("Unexpected MoverMain table");
            foreach(var row in mover.Rows)
            {
                int id=MobCatalog.Number(row,"MoverID");string index=Key(row,"MoverIDX");
                if(id<=0||!ids.Add(id)||!movers.TryAdd(index,new(id,index,Word(row,"WalkSpeed"),Word(row,"RunSpeed"))))
                    throw new InvalidDataException("Duplicate or invalid Mover definition");
            }
        }
        if((upgrades is null)!=(grades is null))throw new InvalidDataException("Incomplete native mount grade tables");
        ushort[] bonuses=[];
        RidingGradeTiming[] timing=[];
        RidingGradeEffect[] effects=[];
        if(upgrades is not null&&grades is not null)
        {
            if(upgrades.Schema.TableName!="MoverUpgradeEffect"||grades.Schema.TableName!="RareMoverSubRate"||
                upgrades.Rows.Count!=grades.Rows.Count||upgrades.Rows.Count is <1 or >256)
                throw new InvalidDataException("Invalid native mount grade count");
            bonuses=upgrades.Rows.Select(row=>Word(row,"RunSpeed")).ToArray();
            timing=upgrades.Rows.Select(row=>new RidingGradeTiming(Column(row,"CastingTime") is {} cast?Word(row,cast):(ushort)0,
                Column(row,"CastingCoolTime") is {} cool?Word(row,cool):(ushort)0)).ToArray();
            effects=upgrades.Rows.Select(row=>
            {
                string[] fields=["HPSPRecoveryTick","HPSPRecovery","AbStateIDX","Strength"];
                var cols=fields.Select(field=>Column(row,field)).ToArray();
                if(cols.All(c=>c is null))return default(RidingGradeEffect);
                if(cols.Any(c=>c is null))throw new InvalidDataException("Incomplete native mount grade effects");
                string state=Key(row,cols[2]!);
                uint strength=Word(row,cols[3]!);
                if(strength>byte.MaxValue)throw new InvalidDataException("Invalid mount effect strength");
                return new RidingGradeEffect(Word(row,cols[0]!),Word(row,cols[1]!),state=="-"?null:state,strength);
            }).ToArray();
        }
        return new(rides,movers,bonuses,timing,effects);
    }

    public static async Task<MountMovementCatalog?> LoadIfPresentAsync(string folder)
    {
        var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        async Task<TableEntry?> Read(string name)
        {
            string path=Path.Combine(folder,name+".shn");
            if(!File.Exists(path))return null;
            if(new FileInfo(path).Length>16*1024*1024||!parser.CanHandle(path))
                throw new InvalidDataException("Unexpected mount SHN envelope "+name);
            var tables=await parser.ReadAsync(path);
            if(tables.Count!=1)throw new InvalidDataException("Expected one mount table "+name);
            return tables[0];
        }
        var rides=await Read("Riding");
        var movers=await Read("MoverMain");
        var upgrades=await Read("MoverUpgradeEffect");
        var grades=await Read("RareMoverSubRate");
        if(rides is null&&movers is null&&upgrades is null&&grades is null)return null;
        return FromTables(rides,movers,upgrades,grades);
    }
}
