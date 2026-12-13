using System.Buffers.Binary;
using System.Net;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Dispatch only on an authenticated World connection, owned by the serial host.
// Returning a reservation does not authenticate a subsequent Zone connection.
public static class WorldSelectionTransport
{
    public static async ValueTask<ZoneReservation?> HandleAsync(FiestaConnection connection,
        WorldSessions.Session session, FiestaPacket request,
        Func<OwnedCharacter, AvatarPresentation?> resolveProfile,
        Func<int, ushort?> resolveLocalZonePort, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(session);
        if (request.Opcode is not (0x1001 or 0x1111) || request.Payload.Length != 1)
            throw new InvalidDataException("Invalid character selection or tutorial frame");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        ZoneReservation? reservation = null;
        bool sent = false;
        try
        {
            ushort error;
            reservation = request.Opcode == 0x1001
                ? session.PrepareWireZoneEntry(request.Payload.Span[0], resolveProfile, out error)
                : session.AnswerWireTutorial(request.Payload.Span[0], out error);
            if (reservation is null && error == 0)
            {
                if (request.Opcode == 0x1001)
                {
                    try { await connection.WritePacketAsync(new FiestaPacket(0x1110,new byte[1]),token); }
                    catch { session.CancelWireTutorial(); throw; }
                }
                return null;
            }
            ushort? port = reservation is null ? null : resolveLocalZonePort(reservation.MapId);
            if (reservation is null || port is null or 0)
            {
                var body = new byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(body, error);
                await connection.WritePacketAsync(new FiestaPacket(0x1002,body),token);
                return null;
            }
            await connection.WritePacketAsync(ZoneEntryCodec.SelectionAck(IPAddress.Loopback,port.Value),token);
            // P1 has no persisted custom UI preferences. Send the explicit
            // local default UI profile only on successful owned World selection.
            // Fixed-size legacy options use the native payload lengths.
            var shortcutSize = new byte[25];
            shortcutSize[0] = 1;
            var windowPosition = new byte[393];
            windowPosition[0] = 1;
            await connection.WritePacketAsync(new FiestaPacket(0x7005, shortcutSize), token);
            await connection.WritePacketAsync(new FiestaPacket(0x700D, windowPosition), token);
            // The original WorldManager send path uses a fixed 0x135-byte
            // shortcut-data body. A zero count represents no saved shortcuts.
            await connection.WritePacketAsync(new FiestaPacket(0x700F, new byte[309]), token);
            foreach (ushort opcode in new ushort[] {0x7032,0x7033,0x7034})
                await connection.WritePacketAsync(new FiestaPacket(opcode,new byte[2]),token);
            sent = true;
            return reservation;
        }
        finally
        {
            if (!sent && reservation is not null) session.CancelZoneEntry(reservation);
        }
    }
}
