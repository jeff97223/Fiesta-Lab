namespace FiestaLab.Core;

// Native MobActionAttack/BackStep/AvoidOverlap. This is a tactical movement
// action around the target, not a solid collision circle around every mob.
public static class NativeMobReposition
{
    private static long Dist(PursuitPoint a,PursuitPoint b)
    {long dx=(long)a.X-b.X,dy=(long)a.Y-b.Y;return dx*dx+dy*dy;}
    public static bool Eligible(PursuitPoint from,PursuitPoint target,int range)
    {
        int near=Math.Min(150,range/4);
        return near>0&&Dist(from,target)<(long)near*near;
    }
    internal static int Draw(Func<int,int> draw,int limit)
    {
        int value=draw(limit);
        return value>=0&&value<limit?value:throw new InvalidOperationException("Invalid native tactic draw");
    }
    public static PursuitPoint? Plan(int mapId,PursuitPoint from,PursuitPoint target,int range,IMobNavigation nav,
        Func<PursuitPoint,PursuitPoint,bool> attackLine,Func<int,int> draw)
    {
        if(mapId<=0||range is <=0 or >1_000_000)return null;
        static bool Valid(PursuitPoint p)=>p.X is >=0 and <=1_000_000&&p.Y is >=0 and <=1_000_000;
        if(!Valid(from)||!Valid(target))return null;
        long dx=(long)from.X-target.X,dy=(long)from.Y-target.Y;
        int radius=range*8/10;
        if(radius==0)return null;
        int distance=ReinforcedMovement.NativeDistance(dx,dy);
        bool Traversable(PursuitPoint p)=>Valid(p)&&p!=from&&nav.CanTraverse(mapId,from,p);
        if(distance>0)
        {
            var radial=new PursuitPoint(target.X+(int)(dx*radius/distance),target.Y+(int)(dy*radius/distance));
            if(Traversable(radial)&&attackLine(target,radial)&&nav.CanTraverse(mapId,target,radial))return radial;
        }
        // Exactly one RandomBox(64) angular candidate, not an arbitrary
        // all-direction path search. Zone uses sin/cos scaled by 1024.
        int angle=Draw(draw,64)*180/64;
        double radians=angle*Math.PI/90;
        long sin=(int)(Math.Sin(radians)*1024),cos=(int)(Math.Cos(radians)*1024);
        var around=new PursuitPoint(target.X+(int)(range*sin*8/1024/10),
            target.Y+(int)(range*cos*8/1024/10));
        return Traversable(around)&&attackLine(around,around)?around:null;
    }
}
