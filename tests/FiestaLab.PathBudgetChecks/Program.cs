using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLab.EmuZone;

int count=0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name);count++;
}
string root=Path.Combine(Path.GetTempPath(),"budget-"+Guid.NewGuid().ToString("N"));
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
    Write(5);
    var terrain=EmuZoneBlockNavigation.Load(1,file);
    PursuitPoint from=new(9,15),goal=new(34,15);
    var nav=new EmuZonePathNavigation(terrain,64,4,256);
    Check(nav.Search(1,from,goal).Status==MobPathStatus.Found,"standalone path found");
    Check(nav.Search(2,from,goal).Status==MobPathStatus.InvalidEndpoint,"wrong map");
    Check(nav.Search(1,from,new(21,15)).Status==MobPathStatus.InvalidEndpoint,"blocked endpoint");
    var tiny=new EmuZonePathNavigation(terrain,1);
    Check(tiny.Search(1,from,goal).Status==MobPathStatus.SearchBudgetExhausted,"local search exhaustion distinct");
    nav.BeginFrame(1);
    for(int i=0;i<4;i++)if(nav.Search(1,from,goal).Status!=MobPathStatus.Found)throw new Exception("early deferral");
    Check(nav.Search(1,from,goal).Status==MobPathStatus.MapBudgetDeferred,"map request cap");
    var stats=nav.EndFrame(1);
    Check(stats.Requests==5 && stats.Searches==4 && stats.Deferred==1 && stats.Expanded<=256,"frame counters");
    nav.BeginFrame(1);
    Check(nav.Search(1,from,goal).Status==MobPathStatus.Found && nav.EndFrame(1).Searches==1,"frame reset");
    var reserve=new EmuZonePathNavigation(terrain,64,100,64);
    reserve.BeginFrame(1);
    Check(reserve.Search(1,from,goal).Status==MobPathStatus.Found,"first reservation admitted");
    Check(reserve.Search(1,from,goal).Status==MobPathStatus.MapBudgetDeferred && reserve.EndFrame(1).Expanded<=64,"expansion reservation protects cap");
    var map=new MapCombatSimulation(1,64,new EmuZoneTargeting(),nav,(_,_,_)=>true,sleepEmptyMaps:true);
    TargetIdentity id=new(1,1);
    map.Roster.Add(id,goal.X,goal.Y,10000);
    for(int i=1;i<=100;i++)
    {
        var actor=new MobActor(1,from,new(0,100,500,20000),new(1500,0,1,1),new(3,30,8),0,1);
        map.AddMob(i,actor,new(0,10),new Damage());
        map.ObserveDamage(i,id,10,1000,0);
    }
    var tick=map.Tick(0);
    stats=map.LastPathFrame;
    Check(stats.Requests==100 && stats.Searches==4 && stats.Deferred==96 && stats.Expanded<=256,"100 mobs share one frame budget");
    Check(tick.Mobs.Count==100 && tick.Mobs.Count(m=>m.Result.Motion.Position!=from)==4,"deferred mobs remain stationary safely");
    map.Tick(1);
    Check(map.LastPathFrame.Searches==4 && map.LastPathFrame.Expanded<=256,"next map frame admits more requests");
    var empty=new MapCombatSimulation(1,64,new EmuZoneTargeting(),nav,(_,_,_)=>true);
    empty.Tick(0);
    Check(empty.LastPathFrame==default,"empty map has zero path work");
    Write(8);
    var closed=new EmuZonePathNavigation(EmuZoneBlockNavigation.Load(1,file),64);
    Check(closed.Search(1,from,goal).Status==MobPathStatus.NoRoute,"closed tile graph distinct from exhausted search");
}
finally{Directory.Delete(root,true);}
Console.WriteLine($"{count} path budget checks passed");
if(count!=14)throw new Exception("Unexpected check count");
sealed class Damage:IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim)=>1;
}
