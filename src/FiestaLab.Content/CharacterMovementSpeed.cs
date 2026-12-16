using System.Globalization;
using FiestaLab.Core;

namespace FiestaLab.Content;

// The speed sent on 203E is also the speed consumed by the server trajectory.
// Normal is retained for isolated legacy fixtures that lack ChrCommon.
public readonly record struct CharacterMovementSpeed(ushort Walk, ushort Run)
{
    public static CharacterMovementSpeed Normal => new(33,127);

    // Zone.c so_WalkSpeed/so_RunSpeed apply the parameter multiplier / 1000.
    // The currently implemented action 88 is a reduction, not a haste.
    public CharacterMovementSpeed WithSlow(int reductionPermille)
    {
        long rate=Math.Clamp(1000L-reductionPermille,0L,1000L);
        return new((ushort)(Walk*rate/1000),(ushort)(Run*rate/1000));
    }

    // One 100 ms movement step. Independent rounding of two consecutive XY
    // projections can add at most sqrt(2) units; this envelope is not a speed
    // grant. The authoritative trajectory supplies the actual step.
    public int QuantizedStepBound
    {
        get
        {
            int speed=Math.Max(Walk,Run);
            return speed==0?0:(int)Math.Ceiling(speed/10.0+Math.Sqrt(2));
        }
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
