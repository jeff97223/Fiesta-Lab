using FiestaLab.Core;
namespace FiestaLab.Content;

public sealed record FieldPopulationBinding(FieldDefinition Field,string? Filename);
public sealed record FieldWorldAssembly(CatalogCombatWorld World,IReadOnlyList<FieldGateExclusion> Exclusions);

// Trusted, immutable filename inventory; TXT content is read only on demand.
// Ordinary maps with no file are not assumed empty.
public sealed class FieldPopulationSource
{
    private readonly string folder;
    private readonly MobCatalog mobs;
    private readonly MobWeaponCatalog weapons;
    private readonly Func<FieldDefinition,bool>? enableNormalMagic;
    private readonly AbnormalStateCatalog? curseCatalog;
    private readonly AbnormalStateSavePolicies? cursePolicies;
    private readonly Dictionary<int,FieldPopulationBinding> byId;
    private readonly MobRoamSource roam;
    public IReadOnlyList<FieldPopulationBinding> Bindings {get;}
    public IReadOnlyList<string> UnboundFiles {get;}
    public int AvailableCount => Bindings.Count(b=>b.Filename is not null);

    public FieldPopulationSource(string folder,FieldCatalog fields,MobCatalog mobs,MobWeaponCatalog weapons,
        Func<FieldDefinition,bool>? enableNormalMagic=null,
        AbnormalStateCatalog? curseCatalog=null,AbnormalStateSavePolicies? cursePolicies=null,
        string? worldRoamFolder=null)
    {
        this.folder=Path.GetFullPath(folder);
        roam=new MobRoamSource(Path.Combine(this.folder,"..","MobRoam"),worldRoamFolder);
        ArgumentNullException.ThrowIfNull(fields);
        this.mobs=mobs ?? throw new ArgumentNullException(nameof(mobs));
        this.weapons=weapons ?? throw new ArgumentNullException(nameof(weapons));
        this.enableNormalMagic=enableNormalMagic;
        this.curseCatalog=curseCatalog;this.cursePolicies=cursePolicies;
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string path in Directory.EnumerateFiles(this.folder))
        {
            if(!Path.GetExtension(path).Equals(".txt",StringComparison.OrdinalIgnoreCase))continue;
            if(!files.TryAdd(Path.GetFileNameWithoutExtension(path),Path.GetFileName(path)))
                throw new InvalidDataException("Ambiguous regeneration filename");
        }
        var boundNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bindings=fields.Ordinary.OrderBy(f=>f.RuntimeId).Select(f=>
        {
            files.TryGetValue(f.ClientMap,out var filename);
            if(filename is not null)boundNames.Add(f.ClientMap);
            return new FieldPopulationBinding(f,filename);
        }).ToArray();
        Bindings=Array.AsReadOnly(bindings);
        byId=bindings.ToDictionary(b=>b.Field.RuntimeId);
        UnboundFiles=Array.AsReadOnly(files.Where(kv=>!boundNames.Contains(kv.Key))
            .Select(kv=>kv.Value).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public MobRegenPlan LoadPlan(int runtimeId,uint seed=1,int firstId=1,int maxPopulation=10000)
    {
        if(!byId.TryGetValue(runtimeId,out var binding))throw new KeyNotFoundException("Unknown ordinary field");
        if(binding.Filename is null)throw new FileNotFoundException("No bound MobRegen file",binding.Field.ClientMap);
        var plan=MobRegenPlan.Load(Path.Combine(folder,binding.Filename),mobs,weapons,
            unchecked(seed*16777619u ^ (uint)runtimeId),firstId,maxPopulation,
            enableNormalMagic?.Invoke(binding.Field)==true,curseCatalog,cursePolicies,roam.Find);
        if(!plan.MapName.Equals(binding.Field.ClientMap,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Regeneration map mismatch");
        return plan;
    }

    // Existing strict population path; preserve its behavior for current callers.
    public FieldWorldAssembly CreateWorld(Func<FieldDefinition,CatalogCombatMap> factory,
        FieldPortalPlan portalPlan,uint seed=1,int firstId=1,int maxPopulation=10000) =>
        CreateWorldCore(factory,portalPlan,null,(_,map,plan)=>map.Populate(plan),seed,firstId,maxPopulation);

    // Explicit scenario selection. Real navigation may reject sampled positions;
    // report every exclusion/failure, never silently replace the original population.
    public FieldWorldAssembly CreateNavigableWorld(Func<FieldDefinition,CatalogCombatMap> factory,
        FieldPortalPlan portalPlan,IReadOnlyCollection<int> fieldIds,
        Action<FieldDefinition,MobRegenPlan,NavigablePopulationResult> report,
        uint seed=1,int firstId=1,int maxPopulation=10000,int maxAttempts=32)
    {
        ArgumentNullException.ThrowIfNull(fieldIds);
        ArgumentNullException.ThrowIfNull(report);
        if(fieldIds.Count==0 || fieldIds.Distinct().Count()!=fieldIds.Count)
            throw new ArgumentException("Empty or duplicate scenario fields");
        if(maxAttempts is <1 or >256)throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        var selected=fieldIds.ToHashSet();
        if(selected.Any(id=>!byId.TryGetValue(id,out var b) || b.Filename is null))
            throw new ArgumentException("Scenario requires explicit regeneration files");
        return CreateWorldCore(factory,portalPlan,selected,(field,map,plan)=>
        {
            var result=map.PopulateNavigable(plan,maxAttempts);
            report(field,plan,result);
        },seed,firstId,maxPopulation);
    }

    private FieldWorldAssembly CreateWorldCore(Func<FieldDefinition,CatalogCombatMap> factory,
        FieldPortalPlan portalPlan,HashSet<int>? selected,
        Action<FieldDefinition,CatalogCombatMap,MobRegenPlan> populate,
        uint seed,int firstId,int maxPopulation)
    {
        ArgumentNullException.ThrowIfNull(factory);ArgumentNullException.ThrowIfNull(portalPlan);
        if(firstId<=0 || maxPopulation is <1 or >100000)throw new ArgumentException("Invalid population limits");
        var available=Bindings.Where(b=>b.Filename is not null &&
            (selected is null || selected.Contains(b.Field.RuntimeId))).ToDictionary(b=>b.Field.RuntimeId);
        var world=new CatalogCombatWorld(id=>
        {
            var binding=available[id];
            var plan=LoadPlan(id,seed,firstId,maxPopulation);
            var map=factory(binding.Field) ?? throw new InvalidOperationException("Null field factory result");
            if(map.MapId!=id || map.MobCount!=0 || map.Roster.Count!=0 || map.DropCount!=0)
                throw new InvalidOperationException("Field factory must provide empty matching map");
            populate(binding.Field,map,plan);
            return map;
        });
        foreach(int id in available.Keys.OrderBy(x=>x))world.Register(id);
        var excluded=portalPlan.Exclusions.ToList();
        foreach(var portal in portalPlan.Portals)
        {
            if(!available.ContainsKey(portal.SourceMapId) || !available.ContainsKey(portal.DestinationMapId))
            {
                string reason=selected is null?"No explicit MobRegen file for field":"Field outside prepared scenario";
                excluded.Add(new(portal.Id,reason));continue;
            }
            world.RegisterPortal(portal);
        }
        return new(world,excluded.AsReadOnly());
    }
}
