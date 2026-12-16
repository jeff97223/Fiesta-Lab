namespace FiestaLab.Core;

// Zone.c MobActionWander: a short walk on a successful 5/100 draw,
// a periodic transition to MobAction2Region, and a distinct NoBrain/roaming policy.
// Roaming uses an explicit number and distance instead of the wander metronomes.
// Named MobRoamingPath routes replace the ordinary Wander branch only.
internal sealed class NativeMobWander
{
    private readonly Func<int,int> draw;
    private readonly Func<PursuitPoint,PursuitPoint,bool> attackLine;
    private readonly int restTenths;
    private long nextWalk=-1, nextReturn=-1, restUntil=-1;
    private readonly int? roamingCount;
    private readonly int roamingDistance;
    private int roamingAttempts;
    private readonly NativeMobRoute? route;
    private int routeIndex=1,routeDirection=1;
    public PursuitPoint? PatrolAnchor=>route?.Points[routeIndex];
    public PursuitPoint? Goal {get;private set;}
    public NativeMobWander(Func<int,int> draw,Func<PursuitPoint,PursuitPoint,bool> attackLine,int restMilliseconds,int? roamingCount=null,int roamingDistance=0,NativeMobRoute? route=null)
    {
        if(roamingCount is <0 or >127||roamingDistance is <0 or >ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(roamingCount));
        this.route=route;
        this.roamingCount=roamingCount;
        this.roamingDistance=roamingDistance;
        this.draw=draw??throw new ArgumentNullException(nameof(draw));
        this.attackLine=attackLine??throw new ArgumentNullException(nameof(attackLine));
        restTenths=restMilliseconds/100;
    }
    public void Suspend(){Goal=null;nextWalk=nextReturn=-1;}
    public void CancelLeg()=>Goal=null;
    // DuringReturn2Regen starts the rest clock only after reaching home.
    public void FinishReturn(int now)
    {
        restUntil=(long)now+restTenths;
        if(roamingCount is null&&route is null)StartCycle(now,restTenths);
    }
    private void StartCycle(long now,int rest=0)
    {
        nextWalk=now+Math.Max(10,rest);
        nextReturn=now+(55+NativeMobReposition.Draw(draw,10))*10L;
    }
    public PursuitPoint? Decide(int mapId,PursuitPoint from,PursuitPoint home,int now,IMobNavigation nav,out bool endCycle)
    {
        endCycle=false;
        if(route is {} patrol)return DecidePatrol(patrol,mapId,from,now,nav);
        if(roamingCount is int count)
        {
            if(Goal is {} activeRoam)
            {
                if(from!=activeRoam)return activeRoam;
                Goal=null;
            }
            // Max count is a 7-bit field. Even a failed destination consumes
            // one attempt in mab_Think; combat does not reset this counter.
            if(count==0)
            {
                endCycle=from!=home;
                return null;
            }
            if(roamingAttempts>=count)
            {
                roamingAttempts=0;endCycle=true;return null;
            }
            if(now<=restUntil)return null;
            roamingAttempts++;
            return Plan(mapId,from,roamingDistance,nav);
        }
        if(nextReturn<0){StartCycle(now);return null;}
        if(now<=restUntil)return null;
        if(Goal is {} active)
        {
            if(from!=active)return active;
            Goal=null;
            // Do not replay all elapsed metronome pulses while travelling.
            nextWalk=(long)now+10;
        }
        // Native Metronome uses a strict deadline.
        if(now>nextReturn)
        {
            endCycle=true;StartCycle(now,restTenths);return null;
        }
        if(now<=nextWalk)return null;
        nextWalk=(long)now+10;
        if(NativeMobReposition.Draw(draw,100)>=5)return null;
        int distance=30+NativeMobReposition.Draw(draw,20);
        return Plan(mapId,from,distance,nav);
    }
    private PursuitPoint? DecidePatrol(NativeMobRoute patrol,int mapId,PursuitPoint from,int now,IMobNavigation nav)
    {
        if(now<=restUntil)return null;
        if(Goal is {} active&&from!=active)return active;
        Goal=null;
        var point=patrol.Points[routeIndex];
        long dx=(long)point.X-from.X,dy=(long)point.Y-from.Y;
        // mrp_Next: native squared arrival distance <101. A completed
        // travel is evaluated only on the next AI pulse.
        if(dx*dx+dy*dy<101)
        {
            if(routeDirection<0&&routeIndex==0)
            {routeDirection=1;routeIndex=1;}
            else if(routeDirection>0&&routeIndex==patrol.Points.Count-1)
            {
                if(patrol.Rotate)routeIndex=0;
                else {routeDirection=-1;routeIndex--;}
            }
            else routeIndex+=routeDirection;
            restUntil=(long)now+50;
            return null;
        }
        // Authored absolute point; do not jump to the terminal or invent
        // a detour when native FindBlockLocate correction is unavailable.
        if(!attackLine(point,point)||!nav.CanTraverse(mapId,from,point))return null;
        Goal=point;return point;
    }
    private PursuitPoint? Plan(int mapId,PursuitPoint from,int distance,IMobNavigation nav)
    {
        if(distance==0)return null;
        int angle=NativeMobReposition.Draw(draw,64)*180/64;
        double radians=angle*Math.PI/90;
        int dx=(int)(Math.Sin(radians)*1024)*distance/1024;
        int dy=(int)(Math.Cos(radians)*1024)*distance/1024;
        var goal=new PursuitPoint(from.X+dx,from.Y+dy);
        // Native FindBlockLocate can adjust a blocked point. Until that search
        // is reconstructed, decline the candidate rather than invent a detour.
        if(goal==from||goal.X is <0 or >1_000_000||goal.Y is <0 or >1_000_000||
            !attackLine(goal,goal)||!nav.CanTraverse(mapId,from,goal))return null;
        Goal=goal;return goal;
    }
}
