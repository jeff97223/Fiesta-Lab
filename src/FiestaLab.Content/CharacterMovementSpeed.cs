using System.Globalization;
using FiestaLab.Core;

namespace FiestaLab.Content;

// The speed sent on 203E is also the speed consumed by the server trajectory.
// Normal is retained for isolated legacy fixtures that lack ChrCommon.
public readonly record struct CharacterMovementSpeed(ushort Walk, ushort Run)
{
    public static CharacterMovementSpeed Normal => new(33,127);

    // Zone.c aeo_ParameterEnchant adds 20 and subtracts 88 from
    // the same per-mille rate. Saturate at representable native speeds
    // instead of allowing an overflow to wrap an extreme modifier.
    public CharacterMovementSpeed WithRate(int ratePermille)
    {
        long rate=Math.Max(0,ratePermille);
        return new((ushort)Math.Min(byte.MaxValue,Walk*rate/1000),
            (ushort)Math.Min(short.MaxValue,Run*rate/1000));
    }

    public CharacterMovementSpeed WithSlow(int reductionPermille)=>
        WithRate((int)Math.Clamp(1000L-reductionPermille,0L,1000L));

    // One 100 ms movement step. Independent rounding of two consecutive XY
    // projections can add at most sqrt(2) units; this envelope is not a speed
    // grant. The authoritative trajectory supplies the actual step.
    public int QuantizedStepBound=>StepBound(Math.Max(Walk,Run),100);

    public int QuantizedStepBoundFor(bool running,int elapsedMilliseconds)=>
        StepBound(running?Run:Walk,elapsedMilliseconds);

    private static int StepBound(int speed,int elapsedMilliseconds)
    {
        if(elapsedMilliseconds is <1 or >100)throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds));
        return speed==0?0:(int)Math.Ceiling(speed*(double)elapsedMilliseconds/1000+Math.Sqrt(2));
    }

    public static CharacterMovementSpeed? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if(text.Length>1024*1024)throw new InvalidDataException("Character movement table too large");
        string table="";
        ushort? walk=null,run=null;
        using var reader=new StringReader(text);
        while(reader.ReadLine() is string line)
        {
            var fields=line.Split(';',2)[0].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length==0)continue;
            if(fields[0]=="#table")
            {
                if(fields.Length!=2)throw new InvalidDataException("Invalid movement table name");
                table=fields[1];continue;
            }
            if(table!="Common"||fields.Length<2||fields[0]!="#record"||
                fields[1] is not ("WalkSpeed" or "RunSpeed"))continue;
            if(fields.Length!=3||!ushort.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out ushort speed)||speed==0)
                throw new InvalidDataException("Invalid native movement speed");
            if(fields[1]=="WalkSpeed")
            {
                if(walk.HasValue||speed>byte.MaxValue)throw new InvalidDataException("Invalid or duplicate WalkSpeed");
                walk=speed;
            }
            else
            {
                if(run.HasValue||speed>short.MaxValue)throw new InvalidDataException("Invalid or duplicate RunSpeed");
                run=speed;
            }
        }
        if(!walk.HasValue&&!run.HasValue)return null;
        if(!walk.HasValue||!run.HasValue)throw new InvalidDataException("Incomplete native movement speeds");
        return new(walk.Value,run.Value);
    }
}

// Continuous simulation coordinates are not replaced by a client's reported
// start. Project to integer protocol/world coordinates only at the boundary.
// Immutable previews let the map reject a blocked step without committing it.
public readonly record struct PlayerMovementTrajectory(
    double X,double Y,PursuitPoint Position,PursuitPoint? Destination,bool Running)
{
    public static PlayerMovementTrajectory At(PursuitPoint position)=>
        new(position.X,position.Y,position,null,false);

    public PlayerMovementTrajectory Begin(PursuitPoint authoritative,PursuitPoint goal,bool running)
    {
        var current=Position==authoritative?this:At(authoritative);
        return current with {Destination=goal==authoritative?null:goal,Running=running};
    }

    public PlayerMovementTrajectory Stop()=>this with {Destination=null};

    public PlayerMovementTrajectory Advance(CharacterMovementSpeed speed,int elapsedMilliseconds)
    {
        if(elapsedMilliseconds<0)throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds));
        if(Destination is not PursuitPoint goal)return this;
        double amount=(Running?speed.Run:speed.Walk)*(double)elapsedMilliseconds/1000;
        if(amount<=0)return this;
        double dx=goal.X-X,dy=goal.Y-Y,distance=Math.Sqrt(dx*dx+dy*dy);
        if(distance<=amount)return At(goal);
        double x=X+dx*amount/distance,y=Y+dy*amount/distance;
        var point=new PursuitPoint((int)Math.Round(x,MidpointRounding.AwayFromZero),
            (int)Math.Round(y,MidpointRounding.AwayFromZero));
        return this with {X=x,Y=y,Position=point};
    }
}

// Server monotonic time only. Neither packet count nor any reported client
// time creates movement credit. A bounded catch-up covers ordinary timer jitter.
public sealed class PlayerMovementClock
{
    public const int PulseMilliseconds=25;
    public const int MaximumCatchUpMilliseconds=250;
    private long? last;
    public int Consume(long nowMilliseconds)
    {
        if(nowMilliseconds<0||last is long previous&&nowMilliseconds<previous)
            throw new ArgumentOutOfRangeException(nameof(nowMilliseconds));
        int elapsed=last is long old?(int)Math.Min(nowMilliseconds-old,MaximumCatchUpMilliseconds):0;
        last=nowMilliseconds;
        return elapsed;
    }
}

// Short, map/session-local history of server-validated positions. Used solely
// to validate stale reported origins; never to assign position or grant travel.
// No client timestamp or guessed RTT is trusted.
public sealed class PlayerMovementHistory
{
    public const int WindowMilliseconds=250;
    public const int MaximumWindowMilliseconds=500;
    // 4 ms bins bound the number of records to 126 over 500 ms, even
    // when ingress is much faster than the normal 25 ms movement pulse.
    // Keep an actual sample, not an interpolated or client-reported point.
    private const int BucketMilliseconds=4;
    private readonly (long Time,PursuitPoint Position)[] samples=new (long,PursuitPoint)[128];
    private int head,count;
    public void Reset(){head=0;count=0;}
    public void Record(long now,PursuitPoint point)
    {
        if(now<0)throw new ArgumentOutOfRangeException(nameof(now));
        if(count>0)
        {
            int tail=(head+count-1)%samples.Length;
            if(now<samples[tail].Time)throw new ArgumentOutOfRangeException(nameof(now));
            if(now/BucketMilliseconds==samples[tail].Time/BucketMilliseconds)
            {
                samples[tail]=(now,point);
                return;
            }
        }
        while(count>0&&now-samples[head].Time>MaximumWindowMilliseconds)
        {head=(head+1)%samples.Length;count--;}
        if(count==samples.Length){head=(head+1)%samples.Length;count--;}
        samples[(head+count)%samples.Length]=(now,point);
        count++;
    }

    public static bool WithinNativeTolerance(PursuitPoint a,PursuitPoint b)
    {
        long dx=(long)a.X-b.X,dy=(long)a.Y-b.Y;
        return dx*dx+dy*dy<=40000;
    }

    public int? MatchRecent(PursuitPoint reported,long now,int windowMilliseconds=WindowMilliseconds)
    {
        // Prefer most recent matching actual position, never a speculative future point.
        int window=Math.Clamp(windowMilliseconds,0,MaximumWindowMilliseconds);
        for(int i=count-1;i>=0;i--)
        {
            var sample=samples[(head+i)%samples.Length];
            if(now<sample.Time)continue;
            if(now-sample.Time>window)break;
            if(WithinNativeTolerance(reported,sample.Position))return (int)(now-sample.Time);
        }
        return null;
    }
}

// TCP RTT is an estimate, not the age of a particular Fiesta command.
// Only the history lookup window changes; travel budget and spatial
// tolerance are unchanged. Keep a bounded fallback when telemetry is absent.
public readonly record struct MovementLatency(int RoundTripUs,int MinimumRoundTripUs)
{
    public int HistoryWindowMilliseconds
    {
        get
        {
            long rtt=Math.Max(0,RoundTripUs),minimum=Math.Clamp((long)MinimumRoundTripUs,0,rtt);
            return (int)Math.Clamp((rtt+2*(rtt-minimum)+1999)/2000+25,50,PlayerMovementHistory.MaximumWindowMilliseconds);
        }
    }
}


// A successful kernel query is not a permanent property of the connection.
// Failed/unsupported subsequent queries expire to the existing bounded
// fallback. Age uses the same server monotonic epoch as the movement clock.
public sealed class MovementLatencyEstimate
{
    public const int FreshnessMilliseconds=5000;
    private (MovementLatency Value,long SampledAt)? latest;
    public void Observe(MovementLatency value,long sampledAt)
    {
        if(sampledAt<0)throw new ArgumentOutOfRangeException(nameof(sampledAt));
        if(latest is {} prior&&sampledAt<prior.SampledAt)return;
        latest=(value,sampledAt);
    }
    public int HistoryWindowMilliseconds(long now)
        =>latest is {} sample&&now>=sample.SampledAt&&now-sample.SampledAt<=FreshnessMilliseconds
            ?sample.Value.HistoryWindowMilliseconds:PlayerMovementHistory.WindowMilliseconds;
}
