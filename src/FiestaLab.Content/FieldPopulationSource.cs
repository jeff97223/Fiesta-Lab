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
    private readonly Dictionary<int,FieldPopulationBinding> byId;
    public IReadOnlyList<FieldPopulationBinding> Bindings {get;}
    public IReadOnlyList<string> UnboundFiles {get;}
    public int AvailableCount => Bindings.Count(b=>b.Filename is not null);

    public FieldPopulationSource(string folder,FieldCatalog fields,MobCatalog mobs,MobWeaponCatalog weapons)
    {
        this.folder=Path.GetFullPath(folder);
        ArgumentNullException.ThrowIfNull(fields);
        this.mobs=mobs ?? throw new ArgumentNullException(nameof(mobs));
        this.weapons=weapons ?? throw new ArgumentNullException(nameof(weapons));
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
            unchecked(seed*16777619u ^ (uint)runtimeId),firstId,maxPopulation);
        if(!plan.MapName.Equals(binding.Field.ClientMap,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Regeneration map mismatch");
        return plan;
    }

    // Register only fields with explicit files (including deliberately empty tables).
    // A map with invalid data fails construction before it is published by the world.
    // Host still supplies navigation, combat conversions and access policy.
    public FieldWorldAssembly CreateWorld(Func<FieldDefinition,CatalogCombatMap> factory,
        FieldPortalPlan portalPlan,uint seed=1,int firstId=1,int maxPopulation=10000)
    {
        ArgumentNullException.ThrowIfNull(factory);ArgumentNullException.ThrowIfNull(portalPlan);
        if(firstId<=0 || maxPopulation is <1 or >100000)throw new ArgumentException("Invalid population limits");
        var available=Bindings.Where(b=>b.Filename is not null).ToDictionary(b=>b.Field.RuntimeId);
        var world=new CatalogCombatWorld(id=>
        {
            var binding=available[id];
            var plan=LoadPlan(id,seed,firstId,maxPopulation);
            var map=factory(binding.Field) ?? throw new InvalidOperationException("Null field factory result");
            if(map.MapId!=id || map.MobCount!=0 || map.Roster.Count!=0 || map.DropCount!=0)
                throw new InvalidOperationException("Field factory must provide empty matching map");
            map.Populate(plan);
            return map;
        });
        foreach(int id in available.Keys.OrderBy(x=>x))world.Register(id);
        var excluded=portalPlan.Exclusions.ToList();
        foreach(var portal in portalPlan.Portals)
        {
            if(!available.ContainsKey(portal.SourceMapId) || !available.ContainsKey(portal.DestinationMapId))
            {
                excluded.Add(new(portal.Id,"No explicit MobRegen file for field"));continue;
            }
            world.RegisterPortal(portal);
        }
        return new(world,excluded.AsReadOnly());
    }
}
