using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLab.EmuZone;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
string root = Path.Combine(Path.GetTempPath(), "path-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string file = Path.Combine(root, "A.shbd");
    void Write(params (int X, int Y)[] walls)
    {
        byte[] b = new byte[16]; // 8x8 tiles
        BinaryPrimitives.WriteInt32LittleEndian(b, 1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 8);
        foreach (var (x,y) in walls) b[8+y] |= (byte)(1 << x);
        File.WriteAllBytes(file,b);
    }
    Write((3,0),(3,1),(3,2),(3,3),(3,4));
    var terrain = EmuZoneBlockNavigation.Load(1,file);
    var nav = new EmuZonePathNavigation(terrain);
    PursuitPoint from = new(9,15), goal = new(34,15);
    var decision = new PursuitDecision(PursuitAction.RunToward,goal,new TargetIdentity(1,1));
    Check(!terrain.CanTraverse(1,from,goal),"direct route blocked by wall");
    var path = nav.FindPath(1,from,goal) ?? throw new Exception("missing detour");
    Check(path.Count > 1 && path[^1] == goal,"detour reaches exact destination");
    Check(path.SequenceEqual(nav.FindPath(1,from,goal)!),"deterministic route");
    var prev = from;
    foreach(var p in path)
    {
        if (!terrain.CanTraverse(1,prev,p)) throw new Exception("unsafe path segment");
        prev=p;
    }
    Check(prev == goal,"all segments collision checked");
    Check(nav.FindPath(2,from,goal) is null,"wrong map rejected");
    Check(nav.FindPath(1,from,new(21,15)) is null,"blocked destination rejected");
    Check(nav.FindPath(1,new(-1,0),goal) is null,"invalid start rejected");
    Check(nav.FindPath(1,from,new(9,20))!.SequenceEqual(new[]{new PursuitPoint(9,20)}),"clear route is direct");
    Check(new EmuZonePathNavigation(terrain,1).FindPath(1,from,goal) is null,"expansion cap");
    var motion = new MobMotion(new(3,30,8));
    Check(motion.Step(1,from,decision,0,terrain).Blocked,"legacy navigation unchanged");
    var tracked = new CountingNavigation(nav);
    var pos = from;
    for (int t=0;t<100 && pos!=goal;t++)
    {
        var next=motion.Step(1,pos,decision,0,tracked);
        long dx=next.Position.X-pos.X,dy=next.Position.Y-pos.Y;
        if(next.Blocked || dx*dx+dy*dy>900 || !terrain.CanTraverse(1,pos,next.Position))
            throw new Exception("unsafe motion");
        pos=next.Position;
    }
    Check(pos==goal,"motion follows detour without tunnelling or excess speed");
    Check(tracked.Searches==1,"cached path reused");
    var home = new PursuitDecision(PursuitAction.ReturnHome,from,null);
    for(int t=0;t<100 && pos!=from;t++) pos=motion.Step(1,pos,home,100,tracked).Position;
    Check(pos==from,"return home follows terrain and ignores attack radius");
    var actor = new MobActor(1,from,new(0,100,500,20000),new(1500,0,1,1),new(3,30,8),0,1);
    TargetIdentity id = new(1,1);
    actor.ObserveDamage(id,10,1000,0);
    var index = new MapTargetIndex(1,64,new[]{new TargetCandidate(id,1,goal.X,goal.Y,true,true)});
    var selector = new EmuZoneTargeting();
    for(int t=0;t<100 && actor.Position!=goal;t++) actor.Tick(index,selector,nav,0,t);
    Check(actor.Position==goal && actor.CurrentTarget==id,"actor pursuit integrates planner");
    Write((3,0),(3,1),(3,2),(3,3),(3,4),(3,5),(3,6),(3,7));
    var sealedTerrain=EmuZoneBlockNavigation.Load(1,file);
    var sealedNav=new CountingNavigation(new EmuZonePathNavigation(sealedTerrain));
    var stuck=new MobMotion(new(3,30,8));
    for(int t=0;t<12;t++)
    {
        var step=stuck.Step(1,from,decision,0,sealedNav);
        if(!step.Blocked || step.Position!=from)throw new Exception("crossed closed wall");
    }
    Check(sealedNav.Searches==3,"unreachable path retried at most once every five movement steps");
    Check(sealedNav.FindPath(1,from,goal) is null,"unreachable goal safely rejected");
    Check(stuck.Step(1,from,new(PursuitAction.Idle,null,null),0,sealedNav).Position==from,"idle does not move");
}
finally { Directory.Delete(root,true); }
Console.WriteLine($"{count} pathfinding checks passed");
if(count!=17)throw new Exception("Unexpected check count");

sealed class CountingNavigation(IMobPathNavigation inner) : IMobPathNavigation
{
    public int Searches { get; private set; }
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>inner.CanTraverse(mapId,from,to);
    public IReadOnlyList<PursuitPoint>? FindPath(int mapId,PursuitPoint from,PursuitPoint destination)
    { Searches++; return inner.FindPath(mapId,from,destination); }
}
