using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

/// <summary>Provisional P1 destination-to-step adapter for a loaded session.
/// Wire layouts follow the reviewed movement reference; the existing world
/// validates each actual step. Not the original continuous trajectory model.</summary>
public sealed class ZoneMovementTransport(WorldSessions.Session session)
{
    private PursuitPoint? destination;
    private int stepSize;
    public bool IsMoving => destination.HasValue;

    public bool TryHandle(FiestaPacket packet, out IReadOnlyList<FiestaPacket> reply)
    {
        reply = Array.Empty<FiestaPacket>();
        var body = packet.Payload.Span;
        bool stop = packet.Opcode == 0x2012;
        if ((!stop && packet.Opcode is not (0x2003 or 0x2005 or 0x2017 or 0x2019)) ||
            body.Length != (stop ? 8 : 16) || session.ZonePosition() is not PursuitPoint pos)
            return false;
        var from = ReadPoint(body);
        var to = stop ? from : ReadPoint(body[8..]);
        if (from is not PursuitPoint start || to is not PursuitPoint goal ||
            DistanceSquared(start, pos) > 40000 || (!stop && start == goal))
        {
            reply = Correction(pos);
            return true;
        }
        // A stop cancels the destination, never installs the client's coordinates.
        if (stop || goal == pos) destination = null;
        else
        {
            destination = goal;
            // P1 integer steps at 100 ms: conservatively round the initial 33/127 units/s.
            stepSize = packet.Opcode is 0x2003 or 0x2017 ? 3 : 12;
        }
        return true;
    }

    public IReadOnlyList<FiestaPacket> Tick()
    {
        if (destination is not PursuitPoint goal) return Array.Empty<FiestaPacket>();
        if (session.ZonePosition() is not PursuitPoint pos)
        {
            destination = null;
            return Array.Empty<FiestaPacket>();
        }
        long dx = (long)goal.X - pos.X, dy = (long)goal.Y - pos.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance == 0)
        {
            destination = null;
            return Array.Empty<FiestaPacket>();
        }
        var next = distance <= stepSize ? goal :
            new PursuitPoint(pos.X + (int)(dx * stepSize / distance),
                pos.Y + (int)(dy * stepSize / distance));
        var result = session.MoveZoneStep(next);
        if (result == Outcome.Cooldown) return Array.Empty<FiestaPacket>();
        if (result != Outcome.Ok)
        {
            destination = null;
            return Correction(pos);
        }
        if (next == goal) destination = null;
        return Array.Empty<FiestaPacket>();
    }

    private static PursuitPoint? ReadPoint(ReadOnlySpan<byte> body)
    {
        uint x = BinaryPrimitives.ReadUInt32LittleEndian(body);
        uint y = BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
        return x <= 1_000_000 && y <= 1_000_000 ? new PursuitPoint((int)x, (int)y) : null;
    }

    private static long DistanceSquared(PursuitPoint a, PursuitPoint b)
    {
        long dx = (long)a.X - b.X, dy = (long)a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    private static IReadOnlyList<FiestaPacket> Correction(PursuitPoint pos)
    {
        if (pos.X < 0 || pos.Y < 0) throw new InvalidDataException("Position cannot be represented on this wire profile.");
        var payload = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)pos.X);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)pos.Y);
        return new[] { new FiestaPacket(0x201B, payload) };
    }
}
