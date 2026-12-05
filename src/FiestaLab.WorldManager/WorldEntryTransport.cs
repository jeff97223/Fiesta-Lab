using System.Text;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// One World connection after the host has established its transport framing.
// Admission requires a live, unused ticket issued by the trusted Login service.
public static class WorldEntryTransport
{
    public static async ValueTask<WorldSessions.Session?> AcceptAsync(FiestaConnection connection,
        WorldSessions manager, Func<OwnedCharacter,AvatarPresentation?> resolve, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(resolve);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        WorldSessions.Session? session = null;
        bool success = false;
        try
        {
            var packet = await connection.ReadPacketAsync(token);
            if (packet.Opcode != 0x0C0F || packet.Payload.Length != 320) return null;
            session = Redeem(manager, packet);
            if (session is null)
            {
                await connection.WritePacketAsync(new FiestaPacket(0x0C15, new byte[] {0x44,0}), token);
                return null;
            }
            var list = session.BuildCharacterList(resolve);
            await connection.WritePacketAsync(list, token);
            success = true;
            return session;
        }
        finally
        {
            if (!success)
            {
                try { if (session is not null) _ = session.Close(); }
                finally { connection.Dispose(); }
            }
        }
    }

    private static WorldSessions.Session? Redeem(WorldSessions manager, FiestaPacket packet)
    {
        var name = packet.Payload.Span[..256];
        int end = name.IndexOf((byte)0);
        if (end >= 0) name = name[..end];
        if (name.IsEmpty) return null;
        foreach (byte value in name)
            if (value is < 0x21 or > 0x7e) return null;
        return manager.Open(packet.Payload.Span[256..], Encoding.ASCII.GetString(name));
    }
}
