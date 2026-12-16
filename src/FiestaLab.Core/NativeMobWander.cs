namespace FiestaLab.Core;

// Zone.c MobActionWander: a short walk on a successful 5/100 draw,
// a periodic transition to MobAction2Region, and a distinct NoBrain/roaming policy.
// No script/path substitution: this is only the ordinary random walk branch.
internal sealed class NativeMobWander
{
    private readonly Func<int,int> draw;
    private readonly Func<PursuitPoint,PursuitPoint,bool> attackLine;
    private readonly int restTenths;
    private long nextWalk=-1, nextReturn=-1;
    public PursuitPoint? Goal {get;private set;}
    public NativeMobWander(Func<int,int> draw,Func<PursuitPoint,PursuitPoint,bool> attackLine,int restMilliseconds)
    {
        this.draw=draw??throw new ArgumentNullException(nameof(draw));
        this.attackLine=attackLine??throw new ArgumentNullException(nameof(attackLine));
        restTenths=restMilliseconds/100;
    }
    public void Suspend(){Goal=null;nextWalk=nextReturn=-1;}
    public void CancelLeg()=>Goal=null;
    private void StartCycle(long now,int rest=0)
    {
        nextWalk=now+Math.Max(10,rest);
        nextReturn=now+(55+NativeMobReposition.Draw(draw,10))*10L;
    }
    public PursuitPoint? Decide(int mapId,PursuitPoint from,int now,IMobNavigation nav,out bool endCycle)
    {
        endCycle=false;
        if(nextReturn<0){StartCycle(now);return null;}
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
