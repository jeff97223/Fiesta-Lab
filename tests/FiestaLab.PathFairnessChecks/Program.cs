using System.Buffers.Binary;
using System.Diagnostics;
using FiestaLab.Core;
using FiestaLab.EmuZone;

int count=0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name);count++;
}
string root=Path.Combine(Path.GetTempPath(),"fair-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string file=Path.Combine(root,"A.shbd");
    void Write(int height)
    {
        byte[] b=new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(b,1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4),8);
        for(int y=0;y<height;y++)b[8+y]=1<<3;
        File.WriteAllBytes(file,b);
    }
    const int mobs=300, slots=4, frames=mobs/slots;
    PursuitPoint from=new(9,15),goal=new(34,15);
    Write(8);
    var nav=new EmuZonePathNavigation(EmuZoneBlockNavigation.Load(1,file),64,slots,256);
    Check(nav.GuaranteedFrameSearches==4,"conservative guaranteed slots");
    var seen=new HashSet<int>();
    bool ordered=true, caps=true, distinct=true;
    for(int tick=0;tick<frames;tick++)
    {
        nav.BeginFrame(1);
        for(int id=1;id<=mobs;id++)
        {
            nav.SetActor(1,id);
            var outcome=nav.Search(1,from,goal);
            if(outcome.Status==MobPathStatus.MapBudgetDeferred)continue;
            distinct &= seen.Add(id);
            ordered &= id==seen.Count && outcome.Status==MobPathStatus.NoRoute;
        }
        var stats=nav.EndFrame(1);
        caps &= stats.Requests==mobs && stats.Searches==slots &&
                stats.Deferred==mobs-slots && stats.Expanded<=256;
    }
    Check(caps,"all 75 frames respect caps under persistent demand");
    Check(distinct && seen.Count==mobs,"300 continuously requesting IDs served before any repeat");
    Check(ordered,"oldest waiting IDs served in FIFO order");
    nav.BeginFrame(1);
    nav.SetActor(1,1);
    Check(nav.Search(1,from,goal).Status==MobPathStatus.NoRoute,"cycle continues after first full rotation");
    nav.EndFrame(1);

    var stale=new EmuZonePathNavigation(EmuZoneBlockNavigation.Load(1,file),64,1,64);
    stale.BeginFrame(1);
    stale.SetActor(1,1);stale.Search(1,from,goal);
    stale.SetActor(1,2);stale.Search(1,from,goal);
    stale.EndFrame(1);
    stale.BeginFrame(1);
    stale.SetActor(1,3);
    Check(stale.Search(1,from,goal).Status==MobPathStatus.MapBudgetDeferred,"reservation not stolen by newcomer");
    stale.EndFrame(1);
    stale.BeginFrame(1);
    stale.SetActor(1,3);
    Check(stale.Search(1,from,goal).Status==MobPathStatus.NoRoute,"stale waiter discarded after one active frame");
    stale.EndFrame(1);

    Write(5);
    var terrain=EmuZoneBlockNavigation.Load(1,file);
    var live=new EmuZonePathNavigation(terrain,64,slots,256);
    var map=new MapCombatSimulation(1,64,new EmuZoneTargeting(),live,(_,_,_)=>true,sleepEmptyMaps:true);
    TargetIdentity target=new(1,1);
    map.Roster.Add(target,goal.X,goal.Y,10000);
    for(int id=1;id<=mobs;id++)
    {
        var actor=new MobActor(1,from,new(0,100,500,20000),new(1500,0,1,1),new(3,30,8),0,1);
        map.AddMob(id,actor,new(0,10),new Damage());
        map.ObserveDamage(id,target,10,1000,0);
    }
    var moved=new HashSet<int>();
    bool orderPreserved=true, mapCaps=true, safe=true;
    long searches=0,expanded=0, deferred=0;
    long allocatedBefore=GC.GetAllocatedBytesForCurrentThread();
    var sw=Stopwatch.StartNew();
    for(int tick=0;tick<frames;tick++)
    {
        var result=map.Tick(tick);
        var stats=map.LastPathFrame;
        searches+=stats.Searches;expanded+=stats.Expanded;deferred+=stats.Deferred;
        mapCaps &= stats.Searches<=slots && stats.Expanded<=256;
        orderPreserved &= result.Mobs.Select(m=>m.MobId).SequenceEqual(Enumerable.Range(1,mobs));
        foreach(var m in result.Mobs)
        {
            var p=m.Result.Motion.Position;
            safe &= terrain.CanTraverse(1,p,p);
            if(p!=from)moved.Add(m.MobId);
        }
    }
    sw.Stop();
    long allocated=GC.GetAllocatedBytesForCurrentThread()-allocatedBefore;
    Check(orderPreserved,"combat iteration stays ordered");
    Check(mapCaps,"integrated map stays within caps");
    Check(safe,"all occupied positions remain walkable");
    Check(moved.Count==mobs,"all 300 integrated actors start their detour within 75 ticks");
    Console.WriteLine($"BENCH mobs={mobs} ticks={frames} elapsed_ms={sw.Elapsed.TotalMilliseconds:F3} allocated_bytes={allocated} searches={searches} expanded={expanded} deferred={deferred}");
}
finally{Directory.Delete(root,true);}
Console.WriteLine($"{count} path fairness checks passed");
if(count!=11)throw new Exception("Unexpected check count");
sealed class Damage:IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim)=>1;
}
