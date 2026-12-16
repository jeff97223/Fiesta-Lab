using System.Globalization;
using Fiesta.Emu.Zone.Data;
using Fiesta.Emu.Zone.Mob;
using FiestaLab.Core;

namespace FiestaLab.Content;

public sealed record MobRegenSlot(int Id, MobRegenGroup Group, string MobName,
    int DelayTenths, uint Seed, PursuitPoint Position)
{
    public NativeMobRoute? Route {get;init;}
    public int? FamilyLeaderId {get;init;}
    public MobRegenTiming? Timing {get;init;}
    internal static PursuitPoint Sample(MobRegenGroup group, CrtRandom rng)
    {
        var (x, y) = MobRegenLoc.Sample(group, rng);
        return new(x, y);
    }
    internal Func<PursuitPoint> RespawnSampler()
    {
        if(Route is {} route)return ()=>route.Spawn;
        var rng = new CrtRandom(Seed);
        _ = Sample(Group, rng); // Initial position already used the first draw.
        return () => Sample(Group, rng);
    }
}
public sealed record MobRegenExclusion(string Group, string MobName, int Count, string Reason);

// Strict adapter over the pinned ShineTable reader. Original inputs remain read-only.
public sealed class MobRegenPlan
{
    public string MapName { get; }
    public IReadOnlyList<MobRegenGroup> Groups { get; }
    public IReadOnlyList<MobRegenEntry> Entries { get; }
    public IReadOnlyList<MobRegenSlot> Slots { get; }
    public IReadOnlyList<MobRegenExclusion> Exclusions { get; }
    public int DeclaredPopulation { get; }

    private MobRegenPlan(MobRegenData data, List<MobRegenSlot> slots,
        List<MobRegenExclusion> excluded, int total)
    {
        MapName = data.MapName;
        Groups = Array.AsReadOnly(data.Groups.ToArray());
        Entries = Array.AsReadOnly(data.Entries.Select(e => e with
        { Schedule = Array.AsReadOnly(e.Schedule.ToArray()) }).ToArray());
        Slots = slots.AsReadOnly(); Exclusions = excluded.AsReadOnly(); DeclaredPopulation = total;
    }

    // Reviewed local TXT only. ShineTable itself is not a hostile-file parser.
    public static MobRegenPlan Load(string path, MobCatalog mobs, MobWeaponCatalog weapons,
        uint seed = 1, int firstId = 1, int maxPopulation = 10000,bool includeNormalMagic=false,
        AbnormalStateCatalog? curseCatalog=null,AbnormalStateSavePolicies? cursePolicies=null,
        Func<string,NativeMobRoute?>? routeForGroup=null)
    {
        if (new FileInfo(path).Length > 16 * 1024 * 1024) throw new InvalidDataException("Regen file too large");
        var tables = ShineTable.ParseFile(path);
        ShineTable T(string name) => tables.SingleOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Missing table: " + name);
        var gt = T("MobRegenGroup"); var et = T("MobRegen");
        string S(ShineTable t, IReadOnlyList<string> row, string column)
        {
            string s = t.Get(row, column);
            return !string.IsNullOrWhiteSpace(s) ? s : throw new InvalidDataException("Missing " + column);
        }
        int N(ShineTable t, IReadOnlyList<string> row, string column) =>
            int.TryParse(S(t, row, column), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                ? n : throw new InvalidDataException("Invalid integer " + column);
        foreach (var t in new[]{gt, et})
        {
            if (t.Columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() != t.Columns.Count ||
                t.Rows.Any(r => r.Count != t.Columns.Count))
                throw new InvalidDataException("Invalid row or duplicate column");
        }
        var groups = gt.Rows.Select(r => new MobRegenGroup(S(gt,r,"GroupIndex"),
            S(gt,r,"IsFamily").ToUpperInvariant() switch
            { "Y" => true, "N" => false, _ => throw new InvalidDataException("Unsupported IsFamily value") },
            N(gt,r,"CenterX"), N(gt,r,"CenterY"), N(gt,r,"Width"), N(gt,r,"Height"), N(gt,r,"RangeDegree"))).ToArray();
        var entries = et.Rows.Select(r =>
        {
            var schedule = new List<(int Delta, int Sec)>();
            for (int i = 0; et.Columns.Contains("RegDelta" + i, StringComparer.OrdinalIgnoreCase); i++)
                schedule.Add((N(et,r,"RegDelta"+i), et.Columns.Contains("RegSec"+i, StringComparer.OrdinalIgnoreCase)
                    ? N(et,r,"RegSec"+i) : 0));
            return new MobRegenEntry(S(et,r,"RegenIndex"), S(et,r,"MobIndex"), N(et,r,"MobNum"),
                N(et,r,"KillNum"), N(et,r,"RegStandard"), N(et,r,"RegMin"), N(et,r,"RegMax"), schedule.AsReadOnly());
        }).ToArray();
        return Build(new MobRegenData { MapName = Path.GetFileNameWithoutExtension(path),
            Groups = groups, Entries = entries }, mobs, weapons, seed, firstId, maxPopulation,includeNormalMagic,curseCatalog,cursePolicies,routeForGroup);
    }

    public static MobRegenPlan Build(MobRegenData data, MobCatalog mobs, MobWeaponCatalog weapons,
        uint seed = 1, int firstId = 1, int maxPopulation = 10000,bool includeNormalMagic=false,
        AbnormalStateCatalog? curseCatalog=null,AbnormalStateSavePolicies? cursePolicies=null,
        Func<string,NativeMobRoute?>? routeForGroup=null)
    {
        ArgumentNullException.ThrowIfNull(data); ArgumentNullException.ThrowIfNull(mobs);
        ArgumentNullException.ThrowIfNull(weapons);
        if (string.IsNullOrWhiteSpace(data.MapName) || firstId <= 0 || maxPopulation is < 1 or > 100000 ||
            data.Groups.Count > MobRegenData.MaxSpawnGroups)
            throw new ArgumentException("Invalid map population limits");
        var groups = new Dictionary<string,MobRegenGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in data.Groups)
        {
            long reach = g.IsCircular ? (long)g.Radius + 1 : (long)g.Width + g.Height + 1;
            if (string.IsNullOrWhiteSpace(g.GroupIndex) || g.Width is < 0 or > 16384 ||
                g.Height is < 0 or > 16384 || (g.IsCircular && g.Radius < 0) ||
                Math.Abs((long)g.CenterX) + reach > 1_000_000 ||
                Math.Abs((long)g.CenterY) + reach > 1_000_000 || !groups.TryAdd(g.GroupIndex,g))
                throw new InvalidDataException("Invalid or duplicate regen area");
        }
        long total = 0;
        foreach (var e in data.Entries)
        {
            if (!groups.ContainsKey(e.RegenIndex) || string.IsNullOrWhiteSpace(e.MobIndex) ||
                e.MobNum < 0 || e.KillNum < 0 || e.RegMin < 0 || e.RegMax < e.RegMin ||
                e.RegStandard < 0 || e.RegStandard > int.MaxValue / 10)
                throw new InvalidDataException("Invalid regen row or missing area");
            total += e.MobNum;
            if (total > maxPopulation || (long)firstId + total - 1 > int.MaxValue)
                throw new InvalidDataException("Population limit exceeded");
        }
        var routes=groups.Keys.ToDictionary(name=>name,name=>routeForGroup?.Invoke(name),StringComparer.OrdinalIgnoreCase);
        var random = new CrtRandom(seed);
        var slots = new List<MobRegenSlot>();
        var excluded = new List<MobRegenExclusion>();
        string? CombatExclusion(MobRegenEntry e)
        {
            string? reason = null;
            {
                MobDefinition? mob = null;
                try { mob = mobs.Get(e.MobIndex); }
                catch (KeyNotFoundException) { reason = "Unknown mob"; }
                if (mob is not null)
                {
                    if (!mob.Fightable || mob.Targeting.DetectCode is < 0 or > 2 ||
                        mob.Targeting.DetectRange > 1_000_000 || mob.Targeting.CutDistance > 1_000_000 ||
                        mob.Pursuit.ResetCode is < 0 or > 1 || mob.Pursuit.ReturnCode is < 0 or > 1 ||
                        mob.Pursuit.FollowDistance > 1_000_000 || mob.Pursuit.WalkChaseDistance > 1_000_000)
                        reason = "Unsupported combat definition";
                    else
                    {
                        var weapon=weapons.NormalAgainstPlayer(mob.Name);
                        if(weapon is not {HitType:0} &&
                            !(includeNormalMagic && (MobMagicalStrikeProfiles.Supports(mob,weapon) ||
                                MobMagicalStrikeProfiles.SupportsCurse(mob,weapon,curseCatalog,cursePolicies))))
                            reason=weapon is {HitType:1} && includeNormalMagic
                                ? "Unsupported normal magic profile or abnormal state" : "No supported physical weapon";
                    }
                }
            }
            return reason;
        }
        // Native breeder links all entries in the same family. Never silently
        // admit only the supported members of an otherwise incomplete family.
        var familyReasons=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var familySpawns=new Dictionary<string,MobRegenSlot>(StringComparer.OrdinalIgnoreCase);
        foreach(var family in data.Entries.Where(e=>groups[e.RegenIndex].IsFamily&&e.MobNum>0)
            .GroupBy(e=>e.RegenIndex,StringComparer.OrdinalIgnoreCase))
        {
            var unsupported=family.Select(e=>CombatExclusion(e)).FirstOrDefault(reason=>reason is not null);
            if(unsupported is not null)familyReasons.Add(family.Key,"Family incomplete: "+unsupported);
            else if(family.GroupBy(e=>e.MobIndex,StringComparer.OrdinalIgnoreCase).Any(species=>
                species.First().KillNum>0&&species.First().KillNum<=species.Sum(e=>e.MobNum)))
                familyReasons.Add(family.Key,"Family KillNum survivor termination unresolved");
            else if(family.Any(e=>e.Schedule.Count!=5&&(e.RegStandard<e.RegMin||e.RegStandard>e.RegMax)))
                familyReasons.Add(family.Key,"Family invalid regen timing");
        }
        foreach(var e in data.Entries)
        {
            var g=groups[e.RegenIndex];
            string? reason=g.IsFamily&&familyReasons.TryGetValue(g.GroupIndex,out var why)?why:CombatExclusion(e);
            if (reason is not null)
            {
                // Rows outside the implemented combat population can have
                // distinct native timing semantics (RouCos02 FLOWER1).
                // Preserve their original counts and timing in Entries.
                if(e.RegStandard<e.RegMin || e.RegStandard>e.RegMax)
                    reason += "; standard outside declared min/max";
                excluded.Add(new(g.GroupIndex,e.MobIndex,e.MobNum,reason));
                continue;
            }
            // mb_Set copies the original standard even outside its min/max;
            // mb_Routine clamps the first adjusted result. Partial legacy
            // fixtures retain their previously validated fixed-delay contract.
            var timing=MobRegenTiming.FromSchedule(e.RegStandard,e.RegMin,e.RegMax,e.Schedule);
            if(timing is null&&(e.RegStandard<e.RegMin||e.RegStandard>e.RegMax))
                throw new InvalidDataException("Unsupported combat regen timing: "+e.RegenIndex+"/"+e.MobIndex);
            for (int i = 0; i < e.MobNum; i++)
            {
                uint slotSeed = ((uint)random.rand() << 15) | (uint)random.rand();
                var route=routes[g.GroupIndex];
                int id=checked(firstId+slots.Count);
                var slot=new MobRegenSlot(id,g,e.MobIndex,checked(e.RegStandard*10),slotSeed,
                    route?.Spawn??MobRegenSlot.Sample(g,new CrtRandom(slotSeed))) {Route=route,Timing=timing};
                if(g.IsFamily)
                {
                    if(!familySpawns.TryGetValue(g.GroupIndex,out var leader))
                    {
                        leader=slot with {FamilyLeaderId=id};
                        familySpawns.Add(g.GroupIndex,leader);
                    }
                    slot=slot with {FamilyLeaderId=leader.Id,Position=leader.Position,DelayTenths=leader.DelayTenths,Timing=leader.Timing};
                }
                slots.Add(slot);
            }
        }
        return new(data, slots, excluded, (int)total);
    }
}
