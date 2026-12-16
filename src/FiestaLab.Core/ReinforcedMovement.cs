namespace FiestaLab.Core;

// Server-owned, timestamped trajectory for native ACT_REINFORCERELOC.
// Source is the live caster or the validated field center, never a client
// supplied victim position. No movement credit is accumulated.
public readonly record struct ReinforcedMovement(PursuitPoint Origin,PursuitPoint Destination,
    ushort Speed,bool Backward,long StartedAtMilliseconds,int DurationMilliseconds)
{
    public long EndMilliseconds=>checked(StartedAtMilliseconds+DurationMilliseconds);
    public PursuitPoint PositionAt(long nowMilliseconds)
    {
        long elapsed=Math.Clamp(nowMilliseconds-StartedAtMilliseconds,0L,DurationMilliseconds);
        if(elapsed==DurationMilliseconds)return Destination;
        return new(Origin.X+(int)(((long)Destination.X-Origin.X)*elapsed/DurationMilliseconds),
            Origin.Y+(int)(((long)Destination.Y-Origin.Y)*elapsed/DurationMilliseconds));
    }

    // Zone.c 3067–3095: reduce vectors to the native +/-1024 table
    // envelope, round the Euclidean distance then restore the scale.
    public static int NativeDistance(long dx,long dy)
    {
        int scale=1;
        while(Math.Abs(dx)>1024||Math.Abs(dy)>1024)
        {dx/=2;dy/=2;scale=checked(scale*2);}
        return checked((int)Math.Round(Math.Sqrt(dx*dx+dy*dy),MidpointRounding.ToEven)*scale);
    }

    // Zone.c 4127–4245, 155815–155925: away from source or toward
    // source up to target body size; sample the path in ~8-unit intervals.
    // Approximate ddt_DirectSR using the original 180 angular divisions.
    // Use full segment collision rather than permitting skipped cells.
    public static ReinforcedMovement? Plan(int mapId,PursuitPoint victim,PursuitPoint source,
        int distance,uint keepTimeMs,bool toward,int bodySize,IMobNavigation navigation,long nowMilliseconds)
    {
        static bool Valid(PursuitPoint p)=>p.X is >=0 and <=1_000_000&&p.Y is >=0 and <=1_000_000;
        if(mapId<=0||!Valid(victim)||!Valid(source)||distance is <=0 or >ushort.MaxValue||
            bodySize<0||nowMilliseconds<0||keepTimeMs==0)return null;
        long speed=(long)distance*1000/keepTimeMs;
        if(speed is <1 or >ushort.MaxValue)return null;
        long dx=(long)victim.X-source.X,dy=(long)victim.Y-source.Y;
        int length=toward?Math.Min(distance,Math.Max(0,NativeDistance(dx,dy)-bodySize)):distance;
        if(length==0)return null;
        int signed=toward?-length:length;
        int sx,sy;
        if(dx==0&&dy==0){sx=0;sy=signed;}
        else
        {
            double angle=Math.Atan2(dx,dy)*90/Math.PI;
            if(angle<0)angle+=180;
            double radians=Math.Floor(angle)*Math.PI/90;
            int sin=(int)(Math.Sin(radians)*1024),cos=(int)(Math.Cos(radians)*1024);
            sx=sin*signed/1024;sy=cos*signed/1024;
        }
        int samples=NativeDistance(sx,sy)/8+1;
        var end=victim;
        for(int i=1;i<=samples;i++)
        {
            var next=new PursuitPoint(victim.X+(int)((long)sx*i/samples),victim.Y+(int)((long)sy*i/samples));
            if(!Valid(next)||!navigation.CanTraverse(mapId,end,next))break;
            end=next;
        }
        if(end==victim)return null;
        int duration=(int)Math.Max(1L,(long)NativeDistance((long)end.X-victim.X,(long)end.Y-victim.Y)*1000/speed);
        return new(victim,end,(ushort)speed,!toward,nowMilliseconds,duration);
    }
}
