using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLab.Content;
using FiestaLab.Diagnostics;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record ZoneMovementCorrection(DiagnosticReason Reason,PursuitPoint Position,
    PursuitPoint? ReportedStart,PursuitPoint? Destination);

// Movement is driven by the authoritative 100 ms map actor, not packet count.
// Fractional coordinates survive ticks and repeated destination requests.
// Every projected step still passes through the world movement/collision gate.
public sealed class ZoneMovementTransport(WorldSessions.Session session)
{
    private PlayerMovementTrajectory? trajectory;
    public bool IsMoving => trajectory?.Destination.HasValue==true;
    public ZoneMovementCorrection? LastCorrection {get;private set;}

    public bool TryHandle(FiestaPacket packet, out IReadOnlyList<FiestaPacket> reply)
    {
        LastCorrection=null;
        reply=Array.Empty<FiestaPacket>();
        var body=packet.Payload.Span;
        bool stop=packet.Opcode==0x2012;
        if((!stop&&packet.Opcode is not (0x2003 or 0x2005 or 0x2017 or 0x2019))||
            body.Length!=(stop?8:16)||session.ZonePosition() is not PursuitPoint pos)return false;
        var from=ReadPoint(body);
        var to=stop?from:ReadPoint(body[8..]);
        if(from is not PursuitPoint start||to is not PursuitPoint goal)
        {
            reply=new[]{Correct(pos,DiagnosticReason.InvalidCoordinate,from,to)};
            return true;
        }
        // Native sp_MoveLocationCheck_From: squared distance < 0x9c41.
        if(DistanceSquared(start,pos)>40000)
        {
            reply=new[]{Correct(pos,DiagnosticReason.PositionMismatch,start,goal)};
            return true;
        }
        if(!stop&&start==goal)
        {
            reply=new[]{Correct(pos,DiagnosticReason.StationaryMoveRequest,start,goal)};
            return true;
        }
        var current=trajectory is {} t&&t.Position==pos?t:PlayerMovementTrajectory.At(pos);
        trajectory=stop?current.Stop():current.Begin(pos,goal,packet.Opcode is 0x2005 or 0x2019);
        return true;
    }

    public IReadOnlyList<FiestaPacket> Tick()
    {
        LastCorrection=null;
        var replies=new List<FiestaPacket>(2);
        if(session.ZoneMovementSpeed() is not {} speed||session.ZonePosition() is not PursuitPoint pos)
        {
            trajectory=null;
            return replies;
        }
        if(session.ProjectMovementSpeed(speed) is {} speedPacket)replies.Add(speedPacket);
        if(trajectory is not {} current||current.Destination is not PursuitPoint goal)return replies;
        // A relocation, revive or map handoff must not resume an obsolete path.
        if(current.Position!=pos)
        {
            trajectory=PlayerMovementTrajectory.At(pos);
            return replies;
        }
        if((current.Running?speed.Run:speed.Walk)==0)
        {
            replies.Add(Correct(pos,DiagnosticReason.MovementDisabled,null,goal));
            return replies;
        }
        var next=current.Advance(speed,100);
        if(next.Position==pos)
        {
            trajectory=next; // retain sub-unit progress even on a very slow step
            return replies;
        }
        var result=session.MoveZoneStep(next.Position);
        if(result==Outcome.Cooldown)return replies; // no unused movement is banked
        if(result!=Outcome.Ok)
        {
            replies.Add(Correct(pos,result switch
            {
                Outcome.Blocked=>DiagnosticReason.MovementBlocked,
                Outcome.OutOfRange=>DiagnosticReason.OutOfRange,
                Outcome.Missing=>DiagnosticReason.Unavailable,
                _=>DiagnosticReason.MovementStepRejected
            },null,goal));
            return replies;
        }
        trajectory=next;
        return replies;
    }

    private static PursuitPoint? ReadPoint(ReadOnlySpan<byte> body)
    {
        uint x=BinaryPrimitives.ReadUInt32LittleEndian(body),y=BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
        return x<=1_000_000&&y<=1_000_000?new PursuitPoint((int)x,(int)y):null;
    }

    private static long DistanceSquared(PursuitPoint a,PursuitPoint b)
    {
        long dx=(long)a.X-b.X,dy=(long)a.Y-b.Y;
        return dx*dx+dy*dy;
    }

    private FiestaPacket Correct(PursuitPoint pos,DiagnosticReason reason,PursuitPoint? from,PursuitPoint? goal)
    {
        trajectory=PlayerMovementTrajectory.At(pos);
        LastCorrection=new(reason,pos,from,goal);
        if(pos.X<0||pos.Y<0)throw new InvalidDataException("Position cannot be represented on this wire profile.");
        var payload=new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload,(uint)pos.X);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4),(uint)pos.Y);
        return new FiestaPacket(0x201B,payload);
    }
}
