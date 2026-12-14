using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiestaLab.Content;

// Executable P1 family: simple single-enemy strikes (magical and reviewed physical).
// Unsupported effects are not reinterpreted as damage. All numeric gameplay values come from files.
public sealed record InstantMagicSkill(ushort Id, string IndexName, int DemandLevel, int UseClass,
    int Sp, int Range, int CooldownMs, int CooldownGroup, int GroupCooldownMs,
    int Minimum, int Maximum, int MinimumRate, int MaximumRate,
    int HitRate, int AggroRate, int SwingTimeMs, int HitTimeMs)
{
    public int CastTimeMs { get; init; }
    public bool IsMovingSkill { get; init; }
    public bool IsPhysical { get; init; }
    public string PrerequisiteName { get; init; } = "-";
    public MobSlowSkillEffect? Slow { get; init; }
    public MobBleedSkillEffect? Bleed { get; init; }
    public MobArmourBreakSkillEffect? ArmourBreak { get; init; }
    public int? ReviewedWeaponDemand { get; init; }
}

public readonly record struct MagicWeaponPower(int Minimum, int Maximum);

// Native scrolls use the shared UseSkill row, not the skill being learned.
public sealed record SkillScrollUseTiming(ushort Id,int CastTimeMs,int CooldownMs,bool IsMovingSkill);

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

    private Dictionary<ushort,int> WeaponHands {get;init;}=new();
    // Reviewed ordinary melee subset. Do not silently interpret other native demands.
    public bool CanUseReviewedWeapon(InstantMagicSkill skill,ushort? weaponId)
    {
        if(skill.ReviewedWeaponDemand is not int demand)return true;
        if(weaponId is null)return demand is 2 or 6;
        if(!WeaponHands.TryGetValue(weaponId.Value,out int hands))return false;
        return demand switch {0=>hands==0,1=>hands==1,2 or 3 or 6=>true,_=>false};
    }

    public SkillScrollUseTiming? ScrollUseTiming { get; private init; }
    public SkillScrollUseTiming? PotionUseTiming { get; private init; }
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
        return FromTables(defaults,active,server,view,matrix,items,abnormalStates);
    }

    public static CombatSkillCatalog FromTables(CharacterCreationCatalog defaults,TableEntry active,
        TableEntry server,TableEntry view,TableEntry matrix,TableEntry items,AbnormalStateCatalog? abnormalStates=null)
    {
        var wanted = defaults.Skills.Select(s => (int)s.SkillId).ToHashSet();
        static int N(Dictionary<string, object?> row, string name) => MobCatalog.Number(row, name);
        static string S(Dictionary<string, object?> row, string name) =>
            row.TryGetValue(name, out var raw) && raw is string value ? value :
            throw new InvalidDataException("Missing skill text: " + name);
        static Dictionary<int, Dictionary<string, object?>> Unique(TableEntry t) =>
            t.Rows.GroupBy(r => N(r,"ID")).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
        var activeRows = Unique(active);
        var serverRows = Unique(server);
        var viewRows = Unique(view);
        var columns = matrix.Schema.Columns.Where(c => c.Name != "UseClass").Select(c => c.Name).ToArray();
        var allows = matrix.Rows.ToDictionary(r => N(r,"UseClass"),
            r => columns.Select((name,i) => (name,id:i+1)).Where(x => N(r,x.name) != 0).Select(x => x.id).ToHashSet());
        // Load the ordinary archer physical family even though its combat skills
        // are learned later, not granted to a newly created archer. Runtime
        // ownership/class/level gates below the catalogue are unchanged.
        var archerGroups=allows.Where(pair=>pair.Value.Contains(11) && pair.Value.Count<columns.Length)
            .Select(pair=>pair.Key).ToHashSet();
        // Explicitly reviewed IceBolt family, not a blanket grant of later skills.
        // Ownership and level still belong to the existing learning/cast path.
        bool IceBolt(int id,Dictionary<string,object?> row)=>abnormalStates is not null &&
            id is >=6020 and <=6027 && S(row,"InxName")==$"IceBolt{id-6019:00}";
        // The three ordinary Mage FireBolt ranks use the same reviewed
        // single-target magical path as MagicMissile. Advanced ranks remain
        // outside this slice; no grant of scroll ownership or job change.
        bool FireBolt(int id,Dictionary<string,object?> row)=>
            id is >=6040 and <=6042 && S(row,"InxName")==$"FireBolt{id-6039:00}";
        bool RedSlash(int id,Dictionary<string,object?> row)=>abnormalStates is not null &&
            id is >=40 and <=41&&S(row,"InxName")==$"RedSlash{id-39:00}";
        var definitions = new Dictionary<ushort, InstantMagicSkill>();
        foreach (int id in wanted.Concat(activeRows.Where(pair=>archerGroups.Contains(N(pair.Value,"UseClass"))||
                     IceBolt(pair.Key,pair.Value)||FireBolt(pair.Key,pair.Value)||RedSlash(pair.Key,pair.Value)).Select(pair=>pair.Key)).Distinct())
        {
            if (!activeRows.TryGetValue(id, out var a) || !serverRows.TryGetValue(id, out var s) ||
                !viewRows.TryGetValue(id, out var v)) continue;
            if(id<0 || id>=ushort.MaxValue) continue;
            string name = S(a, "InxName");
            if (name != S(s, "InxName") || name != S(v, "InxName")) continue;
            bool redSlash=RedSlash(id,a);
            bool physical=N(s,"SkillHitType")==0 && N(a,"EffectType")==0 && (archerGroups.Contains(N(a,"UseClass"))||redSlash);
            bool iceBolt=IceBolt(id,a);
            bool magical=(wanted.Contains(id)||iceBolt||FireBolt(id,a)) && N(s,"SkillHitType")==1 && N(a,"EffectType")==1;
            if(!physical && !magical) continue;
            var stateSlots=new[]{"A","B","C","D"}.Where(k=>S(a,"StaName"+k)!="-"&&S(a,"StaName"+k)!="").ToArray();
            MobSlowSkillEffect? slow=null;
            MobBleedSkillEffect? bleed=null;
            MobArmourBreakSkillEffect? armourBreak=null;
            bool boneArrow=id==4120&&name=="BoneArrow01";
            bool puryImpact=id==4060&&name=="PuryImpact01";
            if(stateSlots.Length!=0)
            {
                if(stateSlots.Length!=1||abnormalStates is null)continue;
                string slot=stateSlots[0];
                int strength=N(a,"StaStrength"+slot);
                if(strength<1)continue;
                if(iceBolt&&magical)
                    slow=MobSlowSkillEffect.Resolve(abnormalStates,S(a,"StaName"+slot),(uint)strength,N(a,"StaSucRate"+slot));
                else if((boneArrow||puryImpact)&&physical&&strength==1&&
                    S(a,"StaName"+slot)==(boneArrow?"StaBoneArrow":"StaPuryImpactStun"))
                    bleed=MobBleedSkillEffect.Resolve(abnormalStates,S(a,"StaName"+slot),(uint)strength,N(a,"StaSucRate"+slot));
                else if(redSlash&&physical&&strength==id-39&&S(a,"StaName"+slot)=="StaRedSlash")
                    armourBreak=MobArmourBreakSkillEffect.Resolve(abnormalStates,S(a,"StaName"+slot),(uint)strength,N(a,"StaSucRate"+slot));
                if(slow is null&&bleed is null&&armourBreak is null)continue;
            }
            else if(iceBolt||boneArrow||puryImpact||redSlash)continue; // no damage-only fallback for reviewed stateful skills
            // Do not turn heals, buffs, item skills or field/area casts into a single-target strike.
            if (N(a,"First") != 0 || N(a,"Last") != 0 ||
                N(a,"Area") != 0 || N(a,"TargetNumber") != 1 ||
                N(a,"Range") < 0 || (N(a,"Range")==0&&!redSlash) ||
                (redSlash&&(N(a,"Range")!=0||N(a,"DemandType") is not (0 or 1 or 2 or 3 or 6))) ||
                N(a,"HP") != 0 || N(a,"HPRate") != 0 || N(a,"LP") != 0 || N(a,"SPRate") != 0 ||
                N(a,"UseItem") != 0 || N(a,"DemandItem1") != 0 || N(a,"DemandItem2") != 0 ||
                N(a,"DemandSoul") != 0 || N(a,"HitID") != 0 ||
                (magical && (N(a,"MinWC") != 0 || N(a,"MaxWC") != 0 || N(a,"MinWCRate") != 0 || N(a,"MaxWCRate") != 0)) ||
                (physical && (N(a,"MinMA") != 0 || N(a,"MaxMA") != 0 || N(a,"MinMARate") != 0 || N(a,"MaxMARate") != 0)) ||
                new[]{"A","B","C","D","E"}.Any(k => N(a,"SpecialIndex"+k) != 0)) continue;
            string power=physical?"WC":"MA";
            int demand = N(v,"uiDemandLv"), min = N(a,"Min"+power), max = N(a,"Max"+power);
            int minRate = N(a,"Min"+power+"Rate"), maxRate = N(a,"Max"+power+"Rate");
            if (demand <= 0 || min < 0 || max < min || minRate < 0 || maxRate < 0 ||
                (max == 0 && maxRate == 0)) continue;
            var skill = new InstantMagicSkill((ushort)id,name,demand,N(a,"UseClass"),N(a,"SP"),N(a,"Range"),
                N(a,"DlyTime"),N(a,"DlyGroupNum"),N(a,"DlyTimeGroup"),min,max,minRate,maxRate,
                N(s,physical?"SkilPyHitRate":"SkilMaHitRate"),N(s,"AggroPerDamage"),N(s,"SwingTime"),N(s,"HitTime"))
                { CastTimeMs=N(a,"CastTime"), IsMovingSkill=N(a,"IsMovingSkill")!=0,IsPhysical=physical,
                    PrerequisiteName=S(a,"DemandSk"),Slow=slow,Bleed=bleed,ArmourBreak=armourBreak,
                    ReviewedWeaponDemand=redSlash?N(a,"DemandType"):null };
            if (skill.CastTimeMs < 0 || skill.Sp < 0 || skill.Range > 1_000_000 || skill.CooldownMs < 0 ||
                skill.CooldownGroup < 0 || skill.CooldownGroup > ushort.MaxValue || skill.GroupCooldownMs < 0 ||
                skill.HitRate < 0 || skill.AggroRate < 0 || skill.SwingTimeMs <= 0 || skill.HitTimeMs < 0)
                throw new InvalidDataException("Invalid simple combat skill: " + name);
            definitions.Add(skill.Id, skill);
        }
        var powers = new Dictionary<ushort, MagicWeaponPower>();
        var physicalPowers=new Dictionary<ushort,MagicWeaponPower>();
        var weaponHands=new Dictionary<ushort,int>();
        foreach (var (id,row) in Unique(items))
        {
            if (id < 0 || id >= ushort.MaxValue || N(row,"Class") != 5) continue;
            if(row.ContainsKey("TwoHand")&&N(row,"TwoHand") is int hands&&hands is 0 or 1)
                weaponHands.Add((ushort)id,hands);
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
            WeaponHands=weaponHands,
            ScrollUseTiming=ReadUseTiming("UseSkill"),
            PotionUseTiming=ReadUseTiming("UsePotion")
        };
    }
}
