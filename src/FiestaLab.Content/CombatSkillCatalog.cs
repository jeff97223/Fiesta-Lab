using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// Executable P1 capabilities: single-enemy strikes and living friendly targets, including ungrouped party areas.
// Unsupported effects are not reinterpreted as damage. All numeric gameplay values come from files.
public enum SkillTargetKind { Enemy=0, Me=1, Party=2, Friend=3, Spot=4 }

public readonly record struct SkillImpactStage(int DelayTenths,int DamagePermille);

public sealed record InstantMagicSkill(ushort Id, string IndexName, int DemandLevel, int UseClass,
    int Sp, int Range, int CooldownMs, int CooldownGroup, int GroupCooldownMs,
    int Minimum, int Maximum, int MinimumRate, int MaximumRate,
    int HitRate, int AggroRate, int SwingTimeMs, int HitTimeMs)
{
    public IReadOnlyList<SkillImpactStage> ImpactStages { get; init; }=Array.Empty<SkillImpactStage>();
    public int FlatHp { get; init; }
    public int HpRatePermille { get; init; }
    public int SpRatePermille { get; init; }
    public int SpRateEmpowermentOffset { get; init; }
    public int CastTimeMs { get; init; }
    public bool IsMovingSkill { get; init; }
    public bool IsPhysical { get; init; }
    public SkillTargetKind FirstTarget {get;init;}
    public SkillTargetKind LastTarget {get;init;}
    public int Area {get;init;}
    public int TargetNumber {get;init;}=1;
    public int AreaRadius=>Area>>1;
    public bool IsPartyArea=>IsSupport&&LastTarget==SkillTargetKind.Party&&
        FirstTarget is SkillTargetKind.Me or SkillTargetKind.Party&&AreaRadius>0&&TargetNumber>1;
    public bool IsFriendlyArea=>FirstTarget==SkillTargetKind.Me&&LastTarget==SkillTargetKind.Friend&&
        AreaRadius>0&&TargetNumber>1;
    public bool IsFieldArea=>FirstTarget==SkillTargetKind.Spot&&LastTarget==SkillTargetKind.Enemy&&AreaRadius>0&&TargetNumber>1;
    public int HealAmount {get;init;}
    public bool UsesPassiveHealRate {get;init;}
    public bool UsesPassiveBuffTimeRate {get;init;}
    public SkillStateRemoval? StateRemoval {get;init;}
    public bool IsSupport=>FirstTarget is SkillTargetKind.Me or SkillTargetKind.Party or SkillTargetKind.Friend;
    // Without a party registry the native ungrouped Party scanner selects only self.
    public bool AllowsSupportTarget(bool self)=>IsSupport&&(self||FirstTarget==SkillTargetKind.Friend&&LastTarget==SkillTargetKind.Friend);
    public string PrerequisiteName { get; init; } = "-";
    public IReadOnlyList<AbnormalEffectProfile> Effects {get;init;}=Array.Empty<AbnormalEffectProfile>();
    public int WeaponDemand {get;init;}=2;
    public SkillEmpowermentProfile Empowerment {get;init;}=SkillEmpowermentProfile.Neutral;
    public uint EmpoweredKeepTimeMs {get;init;}
}

public readonly record struct MagicWeaponPower(int Minimum,int Maximum)
{
    public FiestaLab.EmuZone.CombatWeaponMastery Mastery {get;init;}
}

// Native scrolls use the shared UseSkill row, not the skill being learned.
public sealed record SkillScrollUseTiming(ushort Id,int CastTimeMs,int CooldownMs,bool IsMovingSkill);

public enum SkillAdmissionRejection
{
    DuplicateSourceId,
    InvalidId,
    MissingOrAmbiguousServerRow,
    MissingOrAmbiguousViewRow,
    InconsistentIndexName,
    UnsupportedTargetOrEffectType,
    AmbiguousEffectType,
    UnsupportedSpecialAction,
    UnsupportedAbnormalState,
    NoImplementedSupportEffect,
    UnsupportedCombatRequirements,
    InvalidLevelOrPower
}

public sealed class CombatSkillCatalog
{
    private readonly Dictionary<ushort, InstantMagicSkill> skills;
    private readonly Dictionary<int, HashSet<int>> classes;
    private readonly Dictionary<ushort, MagicWeaponPower> weapons;
    private readonly Dictionary<ushort, MagicWeaponPower> physicalWeapons;
    private CombatSkillCatalog(Dictionary<ushort, InstantMagicSkill> skills,
        Dictionary<int, HashSet<int>> classes, Dictionary<ushort, MagicWeaponPower> weapons,
        Dictionary<ushort,MagicWeaponPower> physicalWeapons)
    {
        this.skills = skills;
        this.classes = classes;
        this.weapons = weapons;
        this.physicalWeapons=physicalWeapons;
    }

    private Dictionary<ushort,(int Class,int Hands,int Type)> WeaponTypes {get;init;}=new();
    private Dictionary<ushort,ushort> RankRoots {get;init;}=new();
    private HashSet<ushort> SourceIds {get;init;}=new();
    public bool HasSourceSkill(ushort id)=>SourceIds.Contains(id);
    public ushort RankRoot(ushort skillId)=>RankRoots.GetValueOrDefault(skillId,skillId);
    public SkillEmpowerment TotalEmpowerment(ushort id,IReadOnlyDictionary<ushort,ushort>? points)
    {
        if(points is null)return default;
        var root=RankRoot(id);
        var family=points.Where(k=>RankRoot(k.Key)==root).Select(k=>new SkillEmpowerment(k.Value)).ToArray();
        return SkillEmpowerment.From(family.Sum(x=>x.At(0)),family.Sum(x=>x.At(1)),family.Sum(x=>x.At(2)),family.Sum(x=>x.At(3)));
    }
    public int SourceCount {get;private init;}
    public int Count=>skills.Count;
    // Partition of the source rows by the first admission check that rejects each row.
    public IReadOnlyDictionary<SkillAdmissionRejection,int> Rejections {get;private init;} =
        new System.Collections.ObjectModel.ReadOnlyDictionary<SkillAdmissionRejection,int>(new Dictionary<SkillAdmissionRejection,int>());
    public IReadOnlyList<InstantMagicSkill> Definitions=>skills.Values.OrderBy(x=>x.Id).ToArray();

    // WeaponDemandType from Zone.h and native csl_Toggle_CanUseSkill_WeaponType.
    public bool CanUseWeapon(InstantMagicSkill skill,ushort? weaponId,ushort? shieldId=null)
    {
        int demand=skill.WeaponDemand;
        if(demand is 2 or 6)return true;
        ushort? id=demand==7?shieldId:weaponId;
        if(id is null||!WeaponTypes.TryGetValue(id.Value,out var w))return false;
        return demand switch
        {
            0=>w.Hands==0,1=>w.Hands==1,3=>w.Class==5,
            4=>w.Type==13,5=>w.Type==5,7=>w.Class==7,
            8=>w.Type==2,9=>w.Type==10,10=>w.Type==3,11=>w.Type==11,
            12=>w.Type==18,13=>w.Type==17,14=>w.Type==19,_=>false
        };
    }

    public SkillScrollUseTiming? ScrollUseTiming { get; private init; }
    public SkillScrollUseTiming? PotionUseTiming { get; private init; }
    public SkillScrollUseTiming? BuffScrollUseTiming { get; private init; }
    public SkillScrollUseTiming? RideUseTiming {get;private init;}
    public InstantMagicSkill? Find(ushort id) => skills.GetValueOrDefault(id);
    public InstantMagicSkill? FindByIndex(string name)
    {
        var matches=skills.Values.Where(s=>string.Equals(s.IndexName,name,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length==1 ? matches[0] : null;
    }
    public bool CanUse(InstantMagicSkill skill, int characterClass, int level) =>
        level >= skill.DemandLevel && classes.TryGetValue(skill.UseClass, out var set) && set.Contains(characterClass);
    public MagicWeaponPower? Weapon(ushort id) => weapons.TryGetValue(id, out var value) ? value : null;
    public MagicWeaponPower? PhysicalWeapon(ushort id) => physicalWeapons.TryGetValue(id,out var value) ? value : null;

    public static async Task<CombatSkillCatalog> LoadAsync(string directory, CharacterCreationCatalog defaults,
        AbnormalStateCatalog? abnormalStates=null)
    {
        var parser = new ShnDataProvider(new ShnCrypto(), NullLogger<ShnDataProvider>.Instance);
        async Task<TableEntry> Read(string name)
        {
            string path = Path.Combine(directory, name + ".shn");
            if (new FileInfo(path).Length is <= 36 or > 16 * 1024 * 1024 || !parser.CanHandle(path))
                throw new InvalidDataException("Invalid combat skill data: " + name);
            var tables = await parser.ReadAsync(path);
            if (tables.Count != 1 || tables[0].Schema.TableName != Path.GetFileName(name))
                throw new InvalidDataException("Unexpected combat skill table: " + name);
            return tables[0];
        }
        var active = await Read("ActiveSkill");
        var server = await Read("ActiveSkillInfoServer");
        var view = await Read("View/ActiveSkillView");
        var matrix = await Read("UseClassTypeInfo");
        var items = await Read("ItemInfo");
        var area=File.Exists(Path.Combine(directory,"AreaSkill.shn"))?await Read("AreaSkill"):null;
        var toggle=File.Exists(Path.Combine(directory,"ToggleSkill.shn"))?await Read("ToggleSkill"):null;
        return FromTables(defaults,active,server,view,matrix,items,abnormalStates,area,toggle,
            File.Exists(Path.Combine(directory,"MultiHitType.shn"))?await Read("MultiHitType"):null,
            File.Exists(Path.Combine(directory,"ActiveSkillGroup.shn"))?await Read("ActiveSkillGroup"):null);
    }

    public static CombatSkillCatalog FromTables(CharacterCreationCatalog defaults,TableEntry active,
        TableEntry server,TableEntry view,TableEntry matrix,TableEntry items,AbnormalStateCatalog? abnormalStates=null,TableEntry? areaSkills=null,TableEntry? toggleSkills=null,TableEntry? multiHit=null,TableEntry? activeSkillGroups=null)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        static int N(Dictionary<string, object?> row, string name) => MobCatalog.Number(row, name);
        static string S(Dictionary<string, object?> row, string name) =>
            row.TryGetValue(name, out var raw) && raw is string value ? value :
            throw new InvalidDataException("Missing skill text: " + name);
        static Dictionary<int, Dictionary<string, object?>> Unique(TableEntry t) =>
            t.Rows.GroupBy(r => N(r,"ID")).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
        // Native auxiliary tables are exclusions by data relationship, not a skill whitelist.
        var areaNames=areaSkills?.Rows.Select(r=>S(r,"AS_SkillInx")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var toggleNames=toggleSkills?.Rows.Select(r=>S(r,"TS_SkillInx")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Native mht_Load/Store (158327–158358 / 44220–44248).
        // Keep only distinct, nonnegative deadlines and damage-only stages.
        // State, zero-damage and stepped-area profiles require separate support.
        var stageGroups=multiHit?.Rows.GroupBy(r=>N(r,"ID")).ToDictionary(g=>g.Key,g=>g.ToArray());
        var activeRows = Unique(active);
        var serverRows = Unique(server);
        var viewRows = Unique(view);
        var columns = matrix.Schema.Columns.Where(c => c.Name != "UseClass").Select(c => c.Name).ToArray();
        var allows = matrix.Rows.ToDictionary(r => N(r,"UseClass"),
            r => columns.Select((name,i) => (name,id:i+1)).Where(x => N(r,x.name) != 0).Select(x => x.id).ToHashSet());
        // SHN has 4 nIMPT columns followed by four contiguous five-value
        // arrays; trailing members have blank names decoded as UndefinedN.
        // Read their actual column positions rather than guessing names.
        IReadOnlyList<int> ReadArray(Dictionary<string,object?> row,string first,int count)
        {
            var cols=active.Schema.Columns;
            int at=Enumerable.Range(0,cols.Count).Single(i=>cols[i].Name==first);
            if(at+count>cols.Count||cols.Skip(at).Take(count).Any(c=>c.Length!=4))
                throw new InvalidDataException("Invalid native empowerment array "+first);
            return Array.AsReadOnly(cols.Skip(at).Take(count).Select(c=>N(row,c.Name)).ToArray());
        }
        SkillEmpowermentProfile Empower(Dictionary<string,object?> row)
        {
            if(!row.ContainsKey("nIMPT"))return SkillEmpowermentProfile.Neutral;
            return new(ReadArray(row,"nIMPT",4),ReadArray(row,"nT0",5),ReadArray(row,"nT1",5),
                ReadArray(row,"nT2",5),ReadArray(row,"nT3",5));
        }
        var names=activeRows.Where(k=>k.Key is >=0 and <65535).GroupBy(k=>S(k.Value,"InxName"),StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>(ushort)g.Single().Key,StringComparer.OrdinalIgnoreCase);
        var roots=new Dictionary<ushort,ushort>();
        foreach(var id in names.Values)
        {
            ushort root=id;var seen=new HashSet<ushort>{id};
            while(names.TryGetValue(S(activeRows[root],"DemandSk"),out ushort previous)&&seen.Add(previous))root=previous;
            roots[id]=root;
        }
        // Zone.c 312873–312895 joins ActiveSkillGroup.InxName into each
        // skill's group list. Only native group 98 (heal) and 99 (duration)
        // consume these specific passive modifiers; other heals/buffs do not.
        var passiveGroups=new Dictionary<string,(bool Heal,bool Buff)>(StringComparer.OrdinalIgnoreCase);
        if(activeSkillGroups is not null)
        {
            foreach(var row in activeSkillGroups.Rows)
            {
                string name=S(row,"InxName");
                int group=N(row,"ActiveSkillGroupIndex");
                var flags=passiveGroups.GetValueOrDefault(name);
                if(group==98)passiveGroups[name]=(true,flags.Buff);
                if(group==99)passiveGroups[name]=(flags.Heal,true);
            }
        }
        var definitions = new Dictionary<ushort, InstantMagicSkill>();
        var rejected = new Dictionary<SkillAdmissionRejection,int>();
        void Reject(SkillAdmissionRejection reason,int count=1) =>
            rejected[reason]=rejected.GetValueOrDefault(reason)+count;
        if(active.Rows.Count>activeRows.Count)
            Reject(SkillAdmissionRejection.DuplicateSourceId,active.Rows.Count-activeRows.Count);
        foreach(var (id,a) in activeRows.OrderBy(pair=>pair.Key))
        {
            if(id<0 || id>=ushort.MaxValue){Reject(SkillAdmissionRejection.InvalidId);continue;}
            if(!serverRows.TryGetValue(id,out var s)){Reject(SkillAdmissionRejection.MissingOrAmbiguousServerRow);continue;}
            if(!viewRows.TryGetValue(id,out var v)){Reject(SkillAdmissionRejection.MissingOrAmbiguousViewRow);continue;}
            string name = S(a, "InxName");
            if (name != S(s, "InxName") || name != S(v, "InxName")){Reject(SkillAdmissionRejection.InconsistentIndexName);continue;}
            bool physical=N(s,"SkillHitType")==0 && N(a,"EffectType")==0;
            bool magical=N(s,"SkillHitType")==1 && N(a,"EffectType")==1;
            int first=N(a,"First"),last=N(a,"Last"),effectType=N(a,"EffectType");
            int area=N(a,"Area"),targets=N(a,"TargetNumber");
            bool circle=area>=2&&targets is >1 and <=255&&N(a,"SkillDegree")==360;
            bool fieldArea=circle&&first==4&&last==0&&(physical||magical)&&
                areaNames is not null&&toggleNames is not null&&!areaNames.Contains(name)&&!toggleNames.Contains(name)&&
                a.ContainsKey("CannotInside")&&N(a,"CannotInside")==0;
            bool friendlyArea=circle&&first==1&&last==3&&effectType is 0 or 1 or 11;
            // A friendly area may carry the magic or physical effect type.
            // Require strictly beneficial states and no offensive power below.
            if(friendlyArea)physical=magical=false;
            bool removal=effectType is 8 or 9&&first==3&&last==3&&area==0&&targets==1;
            bool support=removal||friendlyArea||first is >=1 and <=3&&last is >=1 and <=3&&effectType is 5 or 11;
            if(!physical&&!magical&&!support){Reject(SkillAdmissionRejection.UnsupportedTargetOrEffectType);continue;}
            if(support&&(physical||magical)){Reject(SkillAdmissionRejection.AmbiguousEffectType);continue;}
            int heal=0;
            SkillStateRemoval? stateRemoval=null;
            if(removal)
            {
                stateRemoval=SkillStateRemoval.FromNative(effectType,new[]{"A","B","C","D","E"}.Select(k=>
                    (N(a,"SpecialIndex"+k),N(a,"SpecialValue"+k))));
                if(stateRemoval is null){Reject(SkillAdmissionRejection.UnsupportedSpecialAction);continue;}
            }
            foreach(string k in new[]{"A","B","C","D","E"})
            {
                int special=N(a,"SpecialIndex"+k);
                if(special==0||removal)continue;
                if(!support||effectType!=5||special!=1||heal!=0||
                    !a.ContainsKey("SpecialValue"+k)){heal=-1;break;}
                heal=N(a,"SpecialValue"+k);
                if(heal<=0){heal=-1;break;}
            }
            if(heal<0){Reject(SkillAdmissionRejection.UnsupportedSpecialAction);continue;}
            var effects=new List<AbnormalEffectProfile>();
            bool unsupported=false;
            foreach(string slot in new[]{"A","B","C","D"})
            {
                string stateName=S(a,"StaName"+slot);
                if(stateName is "-" or "")continue;
                int strength=N(a,"StaStrength"+slot);
                int effectChance=N(a,"StaSucRate"+slot);
                // The native enchant branch compares its 0..999 draw directly
                // with this signed DWORD; e.g. Restore's 160000 always procs.
                if(support)effectChance=Math.Min(1000,effectChance);
                var effect=abnormalStates is null||strength<1?null:
                    AbnormalEffectProfile.Resolve(abnormalStates,stateName,(uint)strength,effectChance,support);
                if(effect is null||support&&!effect.IsBeneficial||
                    effect.ForcedAction is {Index:109}&&!fieldArea){unsupported=true;break;}
                effects.Add(effect);
            }
            // Native group-99 periodic recovery has SE_HEALING with no
            // sdi_HEALAMOUNT: its heal is emitted by the supported type-29
            // state, not by inserting an invented direct heal at impact.
            if(support&&effectType==5&&heal==0&&!unsupported&&
                (first!=3||last!=3||area!=0||targets!=1||effects.Count!=1||
                effects[0].SubState.Type!=29||effects[0].HealHpPerTick<=0&&effects[0].HealHpRate<=0))
            {Reject(SkillAdmissionRejection.UnsupportedSpecialAction);continue;}
            if(unsupported||removal&&effects.Count!=0){Reject(SkillAdmissionRejection.UnsupportedAbnormalState);continue;}
            int hitId=N(a,"HitID");
            IReadOnlyList<SkillImpactStage> stages=Array.Empty<SkillImpactStage>();
            if(hitId!=0)
            {
                if(support||fieldArea||first!=0||last!=0||targets!=1||area!=0||effects.Count!=0||
                    stageGroups is null||!stageGroups.TryGetValue(hitId,out var stageRows)||
                    stageRows.Length is <2 or >10||stageRows.Any(r=>N(r,"HitTime")<200||
                        N(r,"DmgRate") is <1 or >1000||N(r,"AbRate")!=0||N(r,"AS_Step")!=0))
                {Reject(SkillAdmissionRejection.UnsupportedCombatRequirements);continue;}
                var candidate=stageRows.Select(r=>new SkillImpactStage(N(r,"HitTime")/100-2,N(r,"DmgRate"))).ToArray();
                if(!candidate.Select(x=>x.DelayTenths).SequenceEqual(candidate.Select(x=>x.DelayTenths).Distinct().Order())||
                    candidate[^1].DelayTenths>N(s,"SwingTime")/100)
                {Reject(SkillAdmissionRejection.UnsupportedCombatRequirements);continue;}
                stages=Array.AsReadOnly(candidate);
            }
            // A supported heal or buff is not a zero-damage offensive strike.
            if (support&&heal==0&&effects.Count==0&&stateRemoval is null){Reject(SkillAdmissionRejection.NoImplementedSupportEffect);continue;}
            // Zone.c 310760–310876 selects by Last. The ungrouped Party scanner
            // (303798–303842) accepts only the caster, even with other players nearby.
            bool partyArea=circle&&support&&first is 1 or 2&&last==2;
            if ((!support&&!fieldArea&&(first!=0||last!=0)) ||
                (!friendlyArea&&!partyArea&&!fieldArea&&(area!=0||targets!=1)) ||
                N(a,"Range") < 0 || N(a,"DemandType") is <0 or >14 ||
                (a.ContainsKey("SkillTargetState")&&N(a,"SkillTargetState")!=0) ||
                N(a,"HP") < 0 || N(a,"HPRate") < 0 || N(a,"LP") != 0 || N(a,"SPRate") < 0 ||
                N(a,"UseItem") != 0 || N(a,"DemandItem1") != 0 || N(a,"DemandItem2") != 0 ||
                N(a,"DemandSoul") != 0 ||
                (magical && (N(a,"MinWC") != 0 || N(a,"MaxWC") != 0 || N(a,"MinWCRate") != 0 || N(a,"MaxWCRate") != 0)) ||
                (physical && (N(a,"MinMA") != 0 || N(a,"MaxMA") != 0 || N(a,"MinMARate") != 0 || N(a,"MaxMARate") != 0)) ||
                (support&&new[]{"MinWC","MaxWC","MinWCRate","MaxWCRate","MinMA","MaxMA","MinMARate","MaxMARate"}.Any(k=>N(a,k)!=0))){Reject(SkillAdmissionRejection.UnsupportedCombatRequirements);continue;}
            string power=physical?"WC":"MA";
            int demand = N(v,"uiDemandLv"), min = N(a,"Min"+power), max = N(a,"Max"+power);
            int minRate = N(a,"Min"+power+"Rate"), maxRate = N(a,"Max"+power+"Rate");
            if (demand <= 0 || min < 0 || max < min || minRate < 0 || maxRate < 0 ||
                (!support&&max == 0 && maxRate == 0)){Reject(SkillAdmissionRejection.InvalidLevelOrPower);continue;}
            var passiveGroup=passiveGroups.GetValueOrDefault(name);
            var skill = new InstantMagicSkill((ushort)id,name,demand,N(a,"UseClass"),N(a,"SP"),N(a,"Range"),
                N(a,"DlyTime"),N(a,"DlyGroupNum"),N(a,"DlyTimeGroup"),min,max,minRate,maxRate,
                support?0:N(s,physical?"SkilPyHitRate":"SkilMaHitRate"),N(s,"AggroPerDamage"),N(s,"SwingTime"),N(s,"HitTime"))
                { ImpactStages=stages,FlatHp=N(a,"HP"),HpRatePermille=N(a,"HPRate"),SpRatePermille=N(a,"SPRate"),
                    CastTimeMs=N(a,"CastTime"), IsMovingSkill=N(a,"IsMovingSkill")!=0,IsPhysical=physical,
                    Area=area,TargetNumber=targets,FirstTarget=(SkillTargetKind)first,LastTarget=(SkillTargetKind)last,HealAmount=heal,
                    UsesPassiveHealRate=passiveGroup.Heal,UsesPassiveBuffTimeRate=passiveGroup.Buff,
                    PrerequisiteName=S(a,"DemandSk"),Effects=effects.AsReadOnly(),StateRemoval=stateRemoval,
                    WeaponDemand=N(a,"DemandType"),Empowerment=Empower(a) };
            if (skill.CastTimeMs < 0 || skill.Sp < 0 || skill.Range > 1_000_000 || skill.CooldownMs < 0 ||
                skill.CooldownGroup < 0 || skill.CooldownGroup > ushort.MaxValue || skill.GroupCooldownMs < 0 ||
                skill.HitRate < 0 || skill.AggroRate < 0 || skill.SwingTimeMs < (support?0:1) || skill.HitTimeMs < 0)
                throw new InvalidDataException("Invalid simple combat skill: " + name);
            definitions.Add(skill.Id, skill);
        }
        var powers = new Dictionary<ushort, MagicWeaponPower>();
        var physicalPowers=new Dictionary<ushort,MagicWeaponPower>();
        var weaponTypes=new Dictionary<ushort,(int Class,int Hands,int Type)>();
        foreach (var (id,row) in Unique(items))
        {
            if (id < 0 || id >= ushort.MaxValue || N(row,"Class") is not (5 or 7)) continue;
            int itemClass=N(row,"Class");
            if(row.ContainsKey("TwoHand")&&row.ContainsKey("WeaponType"))
                weaponTypes.Add((ushort)id,(itemClass,N(row,"TwoHand"),N(row,"WeaponType")));
            if(itemClass!=5)continue;
            int min = N(row,"MinMA"), max = N(row,"MaxMA");
            if (min >= 0 && max >= min) powers.Add((ushort)id,new(min,max));
            min=N(row,"MinWC");max=N(row,"MaxWC");
            if(min>=0 && max>=min) physicalPowers.Add((ushort)id,new(min,max));
        }
        SkillScrollUseTiming? ReadUseTiming(string name)
        {
            var useRows=activeRows.Where(pair=>S(pair.Value,"InxName")==name).ToArray();
            if(useRows.Length!=1 || useRows[0].Key is <0 or >=ushort.MaxValue) return null;
            var row=useRows[0].Value;
            int cast=N(row,"CastTime"), delay=N(row,"DlyTime");
            return cast>=0 && delay>=0
                ? new((ushort)useRows[0].Key,cast,delay,N(row,"IsMovingSkill")!=0) : null;
        }
        return new(definitions,allows,powers,physicalPowers)
        {
            WeaponTypes=weaponTypes,RankRoots=roots,SourceCount=active.Rows.Count,
            Rejections=new System.Collections.ObjectModel.ReadOnlyDictionary<SkillAdmissionRejection,int>(rejected),
            SourceIds=activeRows.Keys.Where(id=>id is >=0 and <65535).Select(id=>(ushort)id).ToHashSet(),
            ScrollUseTiming=ReadUseTiming("UseSkill"),
            PotionUseTiming=ReadUseTiming("UsePotion"),
            BuffScrollUseTiming=ReadUseTiming("UseScroll"),
            RideUseTiming=ReadUseTiming("UseRide")
        };
    }
}
