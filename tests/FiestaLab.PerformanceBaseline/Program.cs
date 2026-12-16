using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using FiestaLab.Core;
using FiestaLab.EmuZone;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int warm = 5, samples = 30;
var selector = new EmuZoneTargeting();
var nav = new OpenNavigation();
Console.WriteLine($"ENV os={RuntimeInformation.OSDescription}; runtime={RuntimeInformation.FrameworkDescription}; logicalCpu={Environment.ProcessorCount}; gcServer={System.Runtime.GCSettings.IsServerGC}");
Console.WriteLine("Synthetic workloads, sequential map owner, Release, no latency simulation or production capacity claim.");

long Measure(string name, Func<int, long> step)
{
    for (int i = 0; i < warm; i++) step(i);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    using var proc = Process.GetCurrentProcess();
    proc.Refresh();
    var cpuBefore = proc.TotalProcessorTime;
    long allocatedBefore = GC.GetTotalAllocatedBytes(true);
    long heapBefore = GC.GetTotalMemory(false);
    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
    double[] durations = new double[samples];
    long checksum = 0;
    var wall = Stopwatch.StartNew();
    for (int i = 0; i < samples; i++)
    {
        long start = Stopwatch.GetTimestamp();
        checksum += step(warm + i);
        durations[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
    wall.Stop();
    long allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
    long heapAfter = GC.GetTotalMemory(false);
    proc.Refresh();
    double cpuMs = (proc.TotalProcessorTime - cpuBefore).TotalMilliseconds;
    Array.Sort(durations);
    double p50 = durations[(int)Math.Ceiling(samples * 0.50) - 1];
    double p95 = durations[(int)Math.Ceiling(samples * 0.95) - 1];
    Console.WriteLine($"BENCH {name} samples={samples} wall_ms={wall.Elapsed.TotalMilliseconds:F3} cpu_ms={cpuMs:F3} p50_ms={p50:F3} p95_ms={p95:F3} max_ms={durations[^1]:F3} allocated_bytes_per_step={allocated / samples} heap_before_bytes={heapBefore} heap_after_bytes={heapAfter} rss_end_bytes={proc.WorkingSet64} gc0={GC.CollectionCount(0)-g0} gc1={GC.CollectionCount(1)-g1} gc2={GC.CollectionCount(2)-g2} checksum={checksum}");
    return checksum;
}

void Targeting(string name, int extent)
{
    const int playerCount = 200, mobCount = 500;
    var random = new Random(7342);
    var players = Enumerable.Range(1, playerCount).Select(i =>
        new TargetCandidate(new((ushort)i, 1), 1, random.Next(-extent, extent+1),
            random.Next(-extent, extent+1), true, true)).ToArray();
    var positions = Enumerable.Range(0, mobCount).Select(_ =>
        (X: random.Next(-extent, extent+1), Y: random.Next(-extent, extent+1), Facing: random.Next(180))).ToArray();
    var profile = new MobTargetingProfile(1, 100, 500, 20000);
    IReadOnlyList<AggroEntry> hate = Array.Empty<AggroEntry>();
    var idx = new MapTargetIndex(1, 64, players);
    long selected = 0;
    int found = 0;
    foreach (var p in positions)
    {
        var full = new TargetingFrame(1, p.X, p.Y, p.Facing, true, profile, 0, players, hate);
        var narrow = idx.BuildFrame(p.X, p.Y, p.Facing, true, profile, 0, hate);
        var f = selector.Select(full); var n = selector.Select(narrow);
        if (f.Target != n.Target || f.Supported != n.Supported || !f.RetainedHate.SequenceEqual(n.RetainedHate))
            throw new Exception("Spatial parity failed: " + name);
        selected += narrow.Candidates.Count;
        if (f.Target is not null) found++;
    }
    Console.WriteLine($"PARITY {name} queries={mobCount} full_candidates={playerCount*mobCount} indexed_candidates={selected} targets_found={found}");
    long Scan(int t, bool indexed)
    {
        // Count the one shared snapshot build in the indexed timing.
        var snapshot = indexed ? new MapTargetIndex(1, 64, players) : null;
        long sum = 0;
        foreach (var p in positions)
        {
            var frame = snapshot is null
                ? new TargetingFrame(1, p.X, p.Y, p.Facing, true, profile, t, players, hate)
                : snapshot.BuildFrame(p.X, p.Y, p.Facing, true, profile, t, hate);
            sum += selector.Select(frame).Target?.Handle ?? 0;
        }
        return sum;
    }
    Measure(name + "_full", t => Scan(t, false));
    Measure(name + "_indexed", t => Scan(t, true));
}

long Maps(string name, int mapCount, int activeMaps, int mobsPerMap, int playersPerActive, bool sleep = false, bool fast = false)
{
    var maps = new MapCombatSimulation[mapCount];
    var mapSelector = new EmuZoneTargeting(fast);
    var strike = new EmuZonePhysicalStrike(new(60, 300, 400, 400), _ => new(60, 150, 120), 500);
    var random = new Random(90210);
    for (int m = 0; m < mapCount; m++)
    {
        var map = new MapCombatSimulation(m+1, 64, mapSelector, nav, (_, _, _) => true, sleepEmptyMaps: sleep);
        maps[m] = map;
        for (int j = 1; j <= (m < activeMaps ? playersPerActive : 0); j++)
            map.Roster.Add(new((ushort)j, 1), random.Next(-500, 501), random.Next(-500, 501), 1_000_000_000);
        for (int j = 1; j <= mobsPerMap; j++)
        {
            var actor = new MobActor(m+1, new(random.Next(-500, 501), random.Next(-500, 501)),
                new(j % 2, 100, 500, 20000), new(1500, 30, 0, 1), new(3, 10, 5), 15, 1);
            map.AddMob(j, actor, new(2, 5), strike, random.Next(180), maxHp: 1000);
        }
    }
    int expected = mapCount * mobsPerMap;
    Console.WriteLine($"LOAD {name} maps={mapCount} active_maps={activeMaps} mobs={expected} players={activeMaps*playersPerActive}");
    return Measure(name, t =>
    {
        int processed = 0, builds = 0, sleeping = 0;
        long applied = 0;
        foreach (var map in maps)
        {
            var result = map.Tick(t);
            processed += result.Mobs.Count;
            builds += result.IndexBuilds;
            if (result.Sleeping) sleeping++;
            foreach (var mob in result.Mobs) applied += mob.Result.AppliedDamage;
        }
        int skipped = sleep && t > 0 ? mapCount - activeMaps : 0;
        if (processed != expected - skipped * mobsPerMap || builds != mapCount - skipped || sleeping != skipped)
            throw new Exception("Unexpected work count");
        return applied;
    });
}
Targeting("sparse_sight", 10000);
Targeting("dense_sight", 300);
Maps("one_map", 1, 1, 100, 20);
Maps("eight_maps", 8, 8, 100, 20);
long empty = Maps("seventy_maps_empty", 70, 0, 100, 20);
long mixed = Maps("seventy_maps_eight_active", 70, 8, 100, 20);
long busy = Maps("seventy_maps_all_active", 70, 70, 100, 20);
if (Maps("seventy_maps_empty_sleep", 70, 0, 100, 20, true) != empty ||
    Maps("seventy_maps_eight_active_sleep", 70, 8, 100, 20, true) != mixed ||
    Maps("seventy_maps_all_active_sleep", 70, 70, 100, 20, true) != busy)
    throw new Exception("Sleep benchmark damage parity failed");
Console.WriteLine("SLEEP PARITY all three workloads preserve damage checksum; exact per-tick work counts checked.");
if (Maps("seventy_maps_eight_active_sleep_fast", 70, 8, 100, 20, true, true) != mixed ||
    Maps("seventy_maps_all_active_sleep_fast", 70, 70, 100, 20, true, true) != busy)
    throw new Exception("Fast path benchmark damage parity failed");
Console.WriteLine("FAST PARITY both active workloads preserve damage checksum; exact work counts checked.");
Maps("dense_single_map", 1, 1, 1000, 200);
// Isolate the actual 25ms pulse cost from the 100ms AI, without an
// artificial client or assumptions about a production network.
void FinePulseLoad(int moving)
{
    const int count=7000;
    var map=new MapCombatSimulation(1,64,selector,nav,(_,_,_)=>true);
    var target=new TargetIdentity(1,1);
    map.Roster.Add(target,10000,0,1_000_000_000);
    var strike=new EmuZonePhysicalStrike(new(60,300,400,400),_=>new(60,150,120),500);
    for(int id=1;id<=count;id++)
    {
        var actor=new MobActor(1,new(0,id%100),new(0,100,500,20000),new(20000,30,0,1),
            MobStepBudget.NativeSpeeds(33,127),10,1);
        map.AddMob(id,actor,new(2,5),strike);
    }
    // Existing targeting has a finite follow horizon; use forced travel to
    // ensure exactly the intended active population for the pulse benchmark.
    map.Tick(0,fineMobMovement:true);
    for(int id=1;id<=moving;id++)
        if(!map.TryBeginMobReinforcedMovement(id,new ReinforcedMovement(new(0,id%100),new(10000,id%100),127,true,0,78740)))
            throw new Exception("Cannot prepare fine load");
    if(map.ActiveFineMobCount!=moving)throw new Exception("Unexpected initial fine schedule");
    Console.WriteLine($"LOAD fine_pulse_{moving} mobs={count} travellers={moving} elapsed_ms=25");
    Measure($"fine_pulse_{moving}",_=>{
        if(map.AdvanceMobMovement(25)||map.ActiveFineMobCount!=moving)throw new Exception("Unexpected fine schedule change");
        return map.ActiveFineMobCount;
    });
}
FinePulseLoad(0);
FinePulseLoad(100);
FinePulseLoad(1000);
FinePulseLoad(7000);
Console.WriteLine("BENCHMARK COMPLETE (no hardware-independent performance threshold).");

sealed class OpenNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId, PursuitPoint from, PursuitPoint to) => true;
}
