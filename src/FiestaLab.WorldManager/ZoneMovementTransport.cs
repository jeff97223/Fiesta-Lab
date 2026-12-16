using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLab.Content;
using FiestaLab.Diagnostics;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record ZoneMovementCorrection(DiagnosticReason Reason,PursuitPoint Position,
    PursuitPoint? ReportedStart,PursuitPoint? Destination);

// Production: monotonic elapsed time on the owning map actor. Combat keeps its
// established 100 ms deadlines. Legacy isolated simulations retain Tick().
public sealed class ZoneMovementTransport(WorldSessions.Session session)
{
    private PlayerMovementTrajectory? trajectory;
    private readonly PlayerMovementClock clock=new();
    private readonly PlayerMovementHistory history=new();
    private long? lastTimestamp;
    private PlayerReinforcedMotion? announcedForce;
    private long announcedForceRevision;
    private CombatRoute? forceRoute;
    private readonly MovementLatencyEstimate latency=new();
    public void ObserveLatency(MovementLatency sample,long sampledAt)=>latency.Observe(sample,sampledAt);
    public int HistoryWindowMilliseconds=>lastTimestamp is long now?latency.HistoryWindowMilliseconds(now):PlayerMovementHistory.WindowMilliseconds;
    internal PeerMovementIntent? PeerIntent=>!session.ZoneMovementRestricted&&trajectory is {} path&&
        !(path.Running&&session.ZoneRunRestricted)&&path.Destination is {} goal&&goal!=path.Position&&
        session.ZoneMovementSpeed() is {} speed&&(path.Running?speed.Run:speed.Walk)>0
            ?new(goal,path.Running,path.Running?speed.Run:speed.Walk):null;
    public bool IsMoving=>trajectory?.Destination.HasValue==true;
    internal void StopForRideCast()
    {
        if(session.ZonePosition() is {} pos)trajectory=PlayerMovementTrajectory.At(pos);
        history.Reset();
    }
    public ZoneMovementCorrection? LastCorrection {get;private set;}
    public int? LastResyncAgeMilliseconds {get;private set;}

    public bool TryHandle(FiestaPacket packet,out IReadOnlyList<FiestaPacket> reply)
    {
        LastCorrection=null;
        LastResyncAgeMilliseconds=null;
        reply=Array.Empty<FiestaPacket>();
        var body=packet.Payload.Span;
        bool stop=packet.Opcode==0x2012;
        if((!stop&&packet.Opcode is not (0x2003 or 0x2005 or 0x2017 or 0x2019))||
            body.Length!=(stop?8:16)||session.ZonePosition() is not PursuitPoint pos)return false;
        if(session.ZoneForcedMotion.HasValue)
        {
            // Client stops/runs cannot cancel or redirect a server-owned force.
            trajectory=PlayerMovementTrajectory.At(pos);history.Reset();
            return true;
        }
        // Never allow an older history to validate a request after relocation.
        if(trajectory is {} prior&&prior.Position!=pos)
        {
            trajectory=PlayerMovementTrajectory.At(pos);
            history.Reset();
        }
        var from=ReadPoint(body);
        var to=stop?from:ReadPoint(body[8..]);
        if(from is not PursuitPoint start||to is not PursuitPoint goal)
        {
            reply=new[]{Correct(pos,DiagnosticReason.InvalidCoordinate,from,to)};
            return true;
        }
        if(!PlayerMovementHistory.WithinNativeTolerance(start,pos))
        {
            int? age=lastTimestamp is long now?history.MatchRecent(start,now,HistoryWindowMilliseconds):null;
            if(age is null)
            {
                reply=new[]{Correct(pos,DiagnosticReason.PositionMismatch,start,goal)};
                return true;
            }
            LastResyncAgeMilliseconds=age;
        }
        // A duplicate destination request at the exact authoritative point
        // is equivalent to stop, not a displacement or a correction. For a
        // different reported point retain the native stationary rejection.
        if(!stop&&start==goal&&goal!=pos)
        {
            reply=new[]{Correct(pos,DiagnosticReason.StationaryMoveRequest,start,goal)};
            return true;
        }
        bool stopping=stop||goal==pos;
        if(stopping)
        {
            // Validate the reported stop cell, but never trust it as a new
            // server position. A late stop ends the current trajectory here.
            if(session.SupportsTimedMovement&&!session.CanStopZoneAt(goal))
            {
                reply=new[]{Correct(pos,DiagnosticReason.MovementBlocked,start,goal)};
                return true;
            }
            var active=trajectory is {} previous&&previous.Position==pos?previous:PlayerMovementTrajectory.At(pos);
            trajectory=active.Stop();
            // The previous path no longer authorizes later stale commands.
            history.Reset();
            if(lastTimestamp is long timestamp)history.Record(timestamp,pos);
            return true;
        }
        bool running=packet.Opcode is 0x2005 or 0x2019;
        if(session.ZoneMovementRestricted||running&&session.ZoneRunRestricted||
            session.ZoneMovementSpeed() is {} speed&&(running?speed.Run:speed.Walk)==0)
        {
            reply=new[]{Correct(pos,DiagnosticReason.MovementDisabled,start,goal)};
            return true;
        }
        // Native walk/run handlers validate the complete requested path before
        // announcing it. Existing isolated non-timed fixtures keep their step gate.
        if(session.SupportsTimedMovement&&!session.CanBeginZonePath(goal))
        {
            reply=new[]{Correct(pos,DiagnosticReason.MovementBlocked,start,goal)};
            return true;
        }
        var current=trajectory is {} t&&t.Position==pos?t:PlayerMovementTrajectory.At(pos);
        trajectory=current.Begin(pos,goal,running);
        reply=session.InterruptNormalAttackForMovement().Concat(session.InterruptUnlaunchedSkill()).Concat(session.InterruptClassicRideCast()).ToArray();
        return true;
    }

    // Called before processing a gameplay request and by the high-resolution
    // actor pulse. The clock consumes each millisecond once, even under spam.
    public IReadOnlyList<FiestaPacket> AdvanceTo(long nowMilliseconds)
    {
        int elapsed=clock.Consume(nowMilliseconds);
        lastTimestamp=nowMilliseconds;
        return Advance(elapsed,nowMilliseconds);
    }

    public IReadOnlyList<FiestaPacket> Tick()=>Advance(100,null);

    internal IReadOnlyList<FiestaPacket> SyncForcedMotion()
    {
        var packets=new List<FiestaPacket>();
        if(forceRoute!=session.CurrentRoute)
        {announcedForce=null;announcedForceRevision=0;forceRoute=session.CurrentRoute;}
        var current=session.ZoneForcedTravel;
        bool impact=current.Revision!=announcedForceRevision&&current.Revision>0;
        if(!impact&&!announcedForce.HasValue&&!current.Motion.HasValue)return packets;
        if(session.ZonePosition() is not {} pos)return packets;
        trajectory=PlayerMovementTrajectory.At(pos);history.Reset();
        if(impact)
        {
            packets.AddRange(session.InterruptForForcedMotion());
            packets.Add(ZoneMobMotionCodec.CancelSkill(session.Handle));
            announcedForceRevision=current.Revision;
        }
        if(current.Motion is {} forced)
        {
            if(announcedForce!=forced)packets.Add(ZoneMobMotionCodec.Reinforced(session.Handle,pos,forced.Plan));
            announcedForce=forced;
        }
        else if(announcedForce.HasValue)
        {
            announcedForce=null;
            // Restore the nominal speed after the temporary forced velocity.
            packets.Add(ZoneMobMotionCodec.Stop(session.Handle,pos));
            if(session.ZoneMovementSpeed() is {} nominal)packets.Add(ZoneMapLoadCodec.EncodeMovementSpeed(nominal));
        }
        return packets;
    }

    private IReadOnlyList<FiestaPacket> Advance(int elapsed,long? now)
    {
        LastCorrection=null;
        LastResyncAgeMilliseconds=null;
        var replies=SyncForcedMotion().ToList();
        if(session.ZoneMovementSpeed() is not {} speed||session.ZonePosition() is not PursuitPoint pos)
        {
            trajectory=null;
            history.Reset();
            return replies;
        }
        if(announcedForce.HasValue)return replies;
        if(session.ProjectMovementSpeed(speed) is {} speedPacket)replies.Add(speedPacket);
        if(trajectory is not {} current||current.Position!=pos)
        {
            if(trajectory.HasValue)history.Reset();
            current=PlayerMovementTrajectory.At(pos);
            trajectory=current;
        }
        if(now is long timestamp)history.Record(timestamp-elapsed,pos);
        // Keep native speed projection separate from the entangle flag.
        // Stop an existing trajectory even if no whole coordinate is due.
        if(current.Destination is {} restrictedGoal&&(session.ZoneMovementRestricted||current.Running&&session.ZoneRunRestricted))
        {
            replies.Add(Correct(pos,DiagnosticReason.MovementDisabled,null,restrictedGoal));
            if(now is long restrictedTime)history.Record(restrictedTime,pos);
            return replies;
        }
        while(elapsed>0&&current.Destination is PursuitPoint goal)
        {
            if((current.Running?speed.Run:speed.Walk)==0)
            {
                replies.Add(Correct(pos,DiagnosticReason.MovementDisabled,null,goal));
                break;
            }
            int segment=now.HasValue?Math.Min(elapsed,PlayerMovementClock.PulseMilliseconds):elapsed;
            var next=current.Advance(speed,segment);
            if(next.Position!=pos)
            {
                var result=now.HasValue?session.MoveZoneElapsed(next.Position,segment,current.Running):session.MoveZoneStep(next.Position);
                if(result==Outcome.Cooldown)break; // no unused movement is banked
                if(result!=Outcome.Ok)
                {
                    replies.Add(Correct(pos,result switch
                    {
                        Outcome.Blocked=>DiagnosticReason.MovementBlocked,
                        Outcome.OutOfRange=>DiagnosticReason.OutOfRange,
                        Outcome.Missing=>DiagnosticReason.Unavailable,
                        _=>DiagnosticReason.MovementStepRejected
                    },null,goal));
                    break;
                }
            }
            trajectory=current=next;
            pos=next.Position;
            elapsed-=segment;
            if(now is long t)history.Record(t-elapsed,pos);
        }
        if(now is long finalTime)history.Record(finalTime,pos);
        return replies;
    }

    private static PursuitPoint? ReadPoint(ReadOnlySpan<byte> body)
    {
        uint x=BinaryPrimitives.ReadUInt32LittleEndian(body),y=BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
        return x<=1_000_000&&y<=1_000_000?new PursuitPoint((int)x,(int)y):null;
    }

    private FiestaPacket Correct(PursuitPoint pos,DiagnosticReason reason,PursuitPoint? from,PursuitPoint? goal)
    {
        trajectory=PlayerMovementTrajectory.At(pos);
        history.Reset();
        LastResyncAgeMilliseconds=null;
        LastCorrection=new(reason,pos,from,goal);
        if(pos.X<0||pos.Y<0)throw new InvalidDataException("Position cannot be represented on this wire profile.");
        var payload=new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload,(uint)pos.X);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4),(uint)pos.Y);
        return new FiestaPacket(0x201B,payload);
    }
}
