using System.Text;
using FiestaLab.Content;
using FiestaLab.Login;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// One World connection after the host has established its transport framing.
// Admission requires a live, unused ticket issued by the trusted Login service.
public static class WorldEntryTransport
{
    public static async ValueTask<WorldSessions.Session?> AcceptAsync(FiestaConnection connection,
        WorldSessions manager, Func<OwnedCharacter,AvatarPresentation?> resolve, ushort seed, CancellationToken ct,
        Action<string>? diagnostic = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(resolve);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        WorldSessions.Session? session = null;
        bool success = false;
        string phase = "SeedWrite";
        string reason = "UnexpectedError";
        try
        {
            // Transport initialization only. The caller configures the receive
            // transform with this same per-connection seed. This frame is not
            // an admission decision and does not issue or redeem a ticket.
            await connection.WritePacketAsync(LoginVersionGate.Seed(seed), token);
            WorldLobbyDiagnostic.Report(diagnostic, "WorldEntry: phase=SeedWrite; event=SeedSent");
            phase = "InitialRead";
            WorldLobbyDiagnostic.Report(diagnostic, "WorldEntry: phase=InitialRead; event=Waiting");
            var packet = await connection.ReadPacketAsync(token);
            WorldLobbyDiagnostic.Report(diagnostic, $"WorldEntry: phase=InitialRead; event=PacketReceived; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}");
            if (packet.Opcode != 0x0C0F || packet.Payload.Length != 320)
            {
                reason = "UnexpectedPacket";
                return null;
            }
            phase = "Admission";
            session = Redeem(manager, packet);
            if (session is null)
            {
                await connection.WritePacketAsync(new FiestaPacket(0x0C15, new byte[] {0x44,0}), token);
                reason = "Rejected";
                return null;
            }
            ConnectionDiagnostics.BindSession(connection,session.DiagnosticSessionId);
            WorldLobbyDiagnostic.Report(diagnostic, "WorldEntry: phase=Admission; event=Accepted");
            phase = "CharacterListBuild";
            var list = session.BuildCharacterList(resolve);
            phase = "CharacterListWrite";
            await connection.WritePacketAsync(list, token);
            success = true;
            reason = "CharacterListSent";
            return session;
        }
        catch (OperationCanceledException)
        {
            reason = ct.IsCancellationRequested ? "ParentCancelled" :
                deadline.IsCancellationRequested ? "DeadlineExpired" : "OperationCancelled";
            throw;
        }
        catch (EndOfStreamException) { reason = "PeerClosed"; throw; }
        catch (IOException) { reason = "TransportError"; throw; }
        catch (System.Net.Sockets.SocketException) { reason = "TransportError"; throw; }
        catch { reason = "Error"; throw; }
        finally
        {
            try
            {
                if (!success)
                {
                    try { if (session is not null) _ = session.Close(); }
                    finally { connection.Dispose(); }
                }
            }
            catch { reason = "CleanupError"; throw; }
            finally
            {
                WorldLobbyDiagnostic.Report(diagnostic, $"WorldEntry: phase={phase}; end={reason}");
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
