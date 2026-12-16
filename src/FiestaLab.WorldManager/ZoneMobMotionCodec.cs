using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// NA2016 ACT/SWING layouts. Motion uses actual server step endpoints;
// speed is derived from the existing P1 100ms simulation, not a new physics rule.
public static class ZoneMobMotionCodec
{
    private static void Point(Span<byte> body, PursuitPoint p)
    {
        if (p.X < 0 || p.Y < 0) throw new InvalidDataException("Negative wire position");
        BinaryPrimitives.WriteUInt32LittleEndian(body,(uint)p.X);
        BinaryPrimitives.WriteUInt32LittleEndian(body[4..],(uint)p.Y);
    }

    public static FiestaPacket Move(ushort handle, PursuitPoint from, PursuitPoint to, bool running)
    {
        double dx=(double)to.X-from.X,dy=(double)to.Y-from.Y;
        ushort speed=(ushort)Math.Clamp(Math.Round(Math.Sqrt(dx*dx+dy*dy)*10),1,ushort.MaxValue);
        return Move(handle,from,to,running,speed);
    }

    // Native 2018/201A: authoritative origin, actual path destination,
    // effective movement speed and zero (non-direct) movement attribute.
    public static FiestaPacket Move(ushort handle,PursuitPoint from,PursuitPoint to,bool running,ushort speed)
    {
        if(speed==0)throw new InvalidDataException("Zero movement speed");
        var body = new byte[22];
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        Point(body.AsSpan(2),from);
        Point(body.AsSpan(10),to);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(18),speed);
        return new FiestaPacket(running?(ushort)0x201A:(ushort)0x2018,body);
    }

    // Zone.c 71180–71274 and Fiesta2.bin.c 145169–145211.
    // The WORD is movement speed, NOT duration. Bit zero is backward.
    public static FiestaPacket Reinforced(ushort handle,PursuitPoint from,ReinforcedMovement plan)
    {
        var move=Move(handle,from,plan.Destination,true,plan.Speed);
        var body=move.Payload.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(20),plan.Backward?(ushort)1:(ushort)0);
        return new FiestaPacket(0x2069,body);
    }
    public static FiestaPacket CancelSkill(ushort handle)
    {
        var body=new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        return new FiestaPacket(0x2456,body);
    }

    public static FiestaPacket Stop(ushort handle, PursuitPoint at)
    {
        var body=new byte[10];
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        Point(body.AsSpan(2),at);
        return new FiestaPacket(0x2013,body);
    }

    public static FiestaPacket Swing(ushort mob, ushort victim, ushort speed, byte index)
    {
        var body=new byte[9];
        BinaryPrimitives.WriteUInt16LittleEndian(body,mob);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),victim);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(5),speed);
        body[7]=index;
        return new FiestaPacket(0x2447,body);
    }

    public static FiestaPacket Impact(ushort mob,ushort victim,int damage,int hp,ushort order,byte index,bool shieldBlocked=false)
    {
        if(damage<0 || hp<0 || order==0 || shieldBlocked&&damage!=0) throw new InvalidDataException("Invalid mob impact");
        var body=new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(body,mob);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),victim);
        if(shieldBlocked)body[4]=8; // native isshieldblock, distinct from ismissed
        else if(damage==0)body[4]=4; // resolved ordinary miss, not a cancellation
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(6),(ushort)Math.Min(damage,ushort.MaxValue));
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8),(uint)hp);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12),order);
        body[14]=index;
        return new FiestaPacket(0x2448,body);
    }

    public static FiestaPacket Health(int hp,ushort order)
    {
        if(hp<0 || order==0) throw new InvalidDataException("Invalid player HP");
        var body=new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(body,(uint)hp);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4),order);
        return new FiestaPacket(0x240E,body);
    }
}
