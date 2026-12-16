using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

public sealed record PassiveSkillViewRow(ushort Id,string IndexName,int DemandLevel,int UseClass);
public sealed record PassiveStateLink(ushort PassiveId,int Condition,int ChancePermille,string StateName,uint Strength);

// Source values from cpl_RecalcParam. Only supported consumers apply them;
// absent gameplay (e.g. Sentinel LP) must not create synthetic character stats.
public readonly record struct PermanentPassive(int Intelligence,int Evasion)
{
    public int PhysicalRateDelta { get; init; }
    public int MagicalRateDelta { get; init; }
    public int HealRateDelta { get; init; }
    public int BuffTimeRateDelta { get; init; }
    public int DamageReductionRateDelta { get; init; }
    public int MagicCriticalDamageRate { get; init; }
    public int CriticalDamageRateDelta { get; init; }
    public int? CastTimePermille { get; init; }
    public int SpiritRecoveryPlus { get; init; }
    public int MaxLightPointsPlus { get; init; }
}

public sealed record StarterSkillSet(IReadOnlyList<ushort> Active, IReadOnlyList<ushort> Passive);

// Classify known starter IDs using the reviewed reference tables, not guessed ID ranges.
public sealed class StarterSkillCatalog
{
    private readonly HashSet<ushort> active;
    private readonly HashSet<ushort> passive;
    private readonly HashSet<ushort> ambiguous;
    private readonly IReadOnlyDictionary<ushort,int> passiveMaxSp;
    // Zone.c 55053–55125: walk learned bitset indices 0..999 in ascending
    // order, assigning (not summing) each nonzero passive Plus.MaxSP.
    public StarterSkillSet MigrateLegacy(IReadOnlyList<ushort> learned)
    {
        // Old runtime granted passives only from native starter data; a colliding
        // learned ID never grants a second entitlement on inference alone.
        var passiveIds = learned.Where(IsUnambiguousPassive).ToArray();
        return new(learned.Where(id=>!IsUnambiguousPassive(id)).ToArray(),passiveIds);
    }

    public int TypedPassiveMaxSp(IReadOnlyList<ushort>? learned)
    {
        int result=0;
        foreach(ushort id in (learned??Array.Empty<ushort>()).Order())
            if(passiveMaxSp.TryGetValue(id,out int value))result=value;
        return result;
    }

    public int PassiveMaxSp(IReadOnlyList<ushort>? learned)
    {
        if(learned is null)return 0;
        int result=0;
        foreach(ushort id in learned.Order())
            if(!ambiguous.Contains(id)&&!active.Contains(id)&&passiveMaxSp.TryGetValue(id,out int value))result=value;
        return result;
    }
    private NativeWeaponMasteryCatalog weaponMasteries = new();
    public FiestaLab.EmuZone.CombatWeaponMastery WeaponMastery(IReadOnlyList<ushort>? learned,InventoryItemDefinition? definition)
        =>weaponMasteries.Resolve(learned,definition);

    private IReadOnlyDictionary<ushort,PermanentPassive> permanent = new Dictionary<ushort,PermanentPassive>();
    public PermanentPassive PassiveParameters(IReadOnlyList<ushort>? learned)
    {
        PermanentPassive total=default;
        foreach(var id in (learned??Array.Empty<ushort>()).Order())
            if(permanent.TryGetValue(id,out var value))
                total=new(Last(value.Intelligence,total.Intelligence),Last(value.Evasion,total.Evasion))
                {
                    PhysicalRateDelta=Last(value.PhysicalRateDelta,total.PhysicalRateDelta),
                    MagicalRateDelta=Last(value.MagicalRateDelta,total.MagicalRateDelta),
                    HealRateDelta=Last(value.HealRateDelta,total.HealRateDelta),
                    BuffTimeRateDelta=Last(value.BuffTimeRateDelta,total.BuffTimeRateDelta),
                    DamageReductionRateDelta=Last(value.DamageReductionRateDelta,total.DamageReductionRateDelta),
                    MagicCriticalDamageRate=Last(value.MagicCriticalDamageRate,total.MagicCriticalDamageRate),
                    CriticalDamageRateDelta=Last(value.CriticalDamageRateDelta,total.CriticalDamageRateDelta),
                    CastTimePermille=value.CastTimePermille??total.CastTimePermille,
                    SpiritRecoveryPlus=Last(value.SpiritRecoveryPlus,total.SpiritRecoveryPlus),
                    MaxLightPointsPlus=Last(value.MaxLightPointsPlus,total.MaxLightPointsPlus)
                };
        return total;
        static int Last(int value,int previous)=>value!=0?value:previous;
    }

    private IReadOnlyDictionary<string,ushort> passiveByName = new Dictionary<string,ushort>();
    private IReadOnlyDictionary<ushort,string> prerequisites = new Dictionary<ushort,string>();
    public PassiveSkillViewRow? PassiveScroll(string index) => passiveByName.TryGetValue(index,out ushort id)
        && id<1000 ? PassiveViews.GetValueOrDefault(id) : null;

    public bool CanLearnPassive(ushort id,IReadOnlyList<ushort> learned)
    {
        if(!prerequisites.TryGetValue(id,out string? required))return false;
        return required is "" or "-" || (passiveByName.TryGetValue(required,out ushort previous) && learned.Contains(previous));
    }

    public IReadOnlyDictionary<ushort,PassiveSkillViewRow> PassiveViews {get;private init;} =
        new Dictionary<ushort,PassiveSkillViewRow>();
    public IReadOnlyList<PassiveStateLink> PassiveStateLinks {get;private init;} = Array.Empty<PassiveStateLink>();
    public bool IsUnambiguousPassive(ushort id)=>passive.Contains(id)&&!active.Contains(id)&&!ambiguous.Contains(id);
    public IReadOnlyList<ushort> AmbiguousIds => ambiguous.Order().ToArray();
    private StarterSkillCatalog(HashSet<ushort> active, HashSet<ushort> passive, HashSet<ushort> ambiguous, IReadOnlyDictionary<ushort,int> passiveMaxSp)
    {
        this.active = active;
        this.passive = passive;
        this.ambiguous = ambiguous;
        this.passiveMaxSp = passiveMaxSp;
    }

    public static async Task<StarterSkillCatalog> LoadAsync(string activePath, string passivePath)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        var ambiguous = new HashSet<ushort>();
        var passiveMaxSp = new Dictionary<ushort,int>();
        var passiveNames=new Dictionary<string,ushort>(StringComparer.OrdinalIgnoreCase);
        var masteries=new NativeWeaponMasteryCatalog();
        var permanentValues=new Dictionary<ushort,PermanentPassive>();
        var passivePrerequisites=new Dictionary<ushort,string>();
        var passiveNamesById=new Dictionary<ushort,string>();
        static string ReadName(Dictionary<string,object?> row,string column)
            => row.TryGetValue(column,out var value)&&value is string text&&!string.IsNullOrWhiteSpace(text)
                ?text:throw new InvalidDataException("Missing passive name: "+column);
        async Task<Fiesta.Collab.Core.Models.TableEntry> ReadTable(string path,string name)
        {
            if (new FileInfo(path).Length > 16 * 1024 * 1024 || !parser.CanHandle(path))
                throw new InvalidDataException("Unexpected skill table");
            var tables = await parser.ReadAsync(path);
            if (tables.Count != 1 || tables[0].Schema.TableName != name ||
                tables[0].Schema.SourceFormat != "shn")
                throw new InvalidDataException("Wrong skill table");
            return tables[0];
        }
        async Task<HashSet<ushort>> Read(string path,string name)
        {
            var table=await ReadTable(path,name);
            var ids = new HashSet<ushort>();
            foreach (var row in table.Rows)
            {
                int id = MobCatalog.Number(row, "ID");
                if (id < 0 || id >= ushort.MaxValue)
                    throw new InvalidDataException("Invalid skill definition");
                if (!ids.Add((ushort)id)) ambiguous.Add((ushort)id);
                if(name=="PassiveSkill")
                {
                    string index=ReadName(row,"InxName");
                    int Value(string name)=>row.ContainsKey(name)?MobCatalog.Number(row,name):0;
                    if(id<1000)permanentValues.Add((ushort)id,new(Value("Intel"),Value("TB"))
                    {
                        PhysicalRateDelta=Value("WCRateUp"),MagicalRateDelta=Value("MARateUp"),
                        HealRateDelta=Value("HealUPRate"),BuffTimeRateDelta=Value("KeepTimeBuffUPRate"),
                        DamageReductionRateDelta=Value("DMG_MinusRate"),MagicCriticalDamageRate=Value("MACriRate"),
                        CriticalDamageRateDelta=Value("CriDmgUpRate"),
                        CastTimePermille=row.ContainsKey("CastingTime")&&Value("CastingTime")!=1000
                            ?Value("CastingTime"):null,
                        SpiritRecoveryPlus=Value("SPRecover"),MaxLightPointsPlus=Value("MaxLP")
                    });
                    if(id<1000)masteries.Add((ushort)id,row);
                    if(row.TryGetValue("DemandSk",out var required)&&required is string previous)
                        passivePrerequisites.Add((ushort)id,previous.Trim());
                    if(!passiveNames.TryAdd(index,(ushort)id)||!passiveNamesById.TryAdd((ushort)id,index))
                        throw new InvalidDataException("Duplicate passive definition");
                }
                if(name=="PassiveSkill"&&id<1000&&row.ContainsKey("MaxSP"))
                {
                    int amount=MobCatalog.Number(row,"MaxSP");
                    if(amount<0)throw new InvalidDataException("Invalid passive MaxSP");
                    if(amount!=0)passiveMaxSp.TryAdd((ushort)id,amount);
                }
            }
            return ids;
        }
        var active=await Read(activePath,"ActiveSkill");
        var passive=await Read(passivePath,"PassiveSkill");
        string directory=Path.GetDirectoryName(Path.GetFullPath(passivePath))!;
        string viewPath=Path.Combine(directory,"View","PassiveSkillView.shn");
        string linksPath=Path.Combine(directory,"PSkillSetAbstate.shn");
        var views=new Dictionary<ushort,PassiveSkillViewRow>();
        var links=new List<PassiveStateLink>();
        if(File.Exists(viewPath))
        {
            foreach(var row in (await ReadTable(viewPath,"PassiveSkillView")).Rows)
            {
                int id=MobCatalog.Number(row,"ID"),level=MobCatalog.Number(row,"DemandLv"),useClass=MobCatalog.Number(row,"UseClass");
                string name=ReadName(row,"InxName");
                if(id is <0 or >=ushort.MaxValue||level<0||useClass<0||
                    !passiveNamesById.TryGetValue((ushort)id,out string? nativeName)||
                    !string.Equals(name,nativeName,StringComparison.OrdinalIgnoreCase)||
                    !views.TryAdd((ushort)id,new((ushort)id,name,level,useClass)))
                    throw new InvalidDataException("Invalid passive view relation");
            }
        }
        if(File.Exists(linksPath))
        {
            foreach(var row in (await ReadTable(linksPath,"PSkillSetAbstate")).Rows)
            {
                string passiveName=ReadName(row,"PS_InxName"),state=ReadName(row,"PS_AbStateInx");
                int condition=MobCatalog.Number(row,"PS_Condition"),
                    chance=MobCatalog.Number(row,"PS_ConditioRate"),
                    strength=MobCatalog.Number(row,"Strength");
                if(!passiveNames.TryGetValue(passiveName,out ushort id)||id>=1000||
                    condition is <0 or >3||chance is <0 or >1000||strength is <1 or >39)
                    throw new InvalidDataException("Invalid native passive state relation");
                links.Add(new(id,condition,chance,state,(uint)strength));
            }
        }
        return new StarterSkillCatalog(active,passive,ambiguous,passiveMaxSp)
        {
            permanent=permanentValues,
            weaponMasteries=masteries,
            passiveByName=passiveNames,
            prerequisites=passivePrerequisites,
            PassiveViews=new System.Collections.ObjectModel.ReadOnlyDictionary<ushort,PassiveSkillViewRow>(views),
            PassiveStateLinks=links.AsReadOnly()
        };
    }

    public StarterSkillSet Classify(CharacterStarterKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        if (!kit.IsValid()) throw new InvalidDataException("Invalid starter kit");
        return Classify(kit.SkillIds);
    }

    public StarterSkillSet Classify(IReadOnlyList<ushort> learned)
    {
        ArgumentNullException.ThrowIfNull(learned);
        var a = new List<ushort>();
        var p = new List<ushort>();
        foreach (ushort id in learned)
        {
            bool isActive = active.Contains(id), isPassive = passive.Contains(id);
            if (ambiguous.Contains(id) || isActive == isPassive)
                throw new InvalidDataException($"Missing or ambiguous starter skill {id}");
            if (isActive) a.Add(id);
            else p.Add(id);
        }
        return new StarterSkillSet(a.AsReadOnly(), p.AsReadOnly());
    }
}
