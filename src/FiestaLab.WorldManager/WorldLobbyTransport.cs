using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record WorldLobbyEntry(WorldSessions.Session Session, ZoneReservation Reservation);

// Serial, already configured transport. No listener or alternate authentication.
// On success the caller owns the session and must keep the World connection
// alive while independently admitting the authorized Zone peer.
public static class WorldLobbyTransport
{
    public static async ValueTask<WorldLobbyEntry?> RunAsync(FiestaConnection connection,
        WorldSessions manager, Func<OwnedCharacter,AvatarPresentation?> resolveProfile,
        CharacterStarterCatalog catalog, CharacterCreationPolicy policy,
        Func<int> allocateCharacterId, Func<string,int?> resolveMap,
        Func<int,ushort?> resolveLocalZonePort, ushort seed, CancellationToken ct,
        Action<string>? diagnostic = null, TimeProvider? clock = null,
        WorldSessions.Session? resumedSession = null)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        var token=limit.Token;
        WorldSessions.Session? session=null;
        bool handedOff=false;
        string phase="Entry";
        string reason="UnexpectedError";
        try
        {
            session=resumedSession ?? await WorldEntryTransport.AcceptAsync(connection,manager,resolveProfile,seed,token,diagnostic);
            if(session is null)
            {
                reason="EntryRejected";
                return null;
            }
            WorldLobbyDiagnostic.Report(diagnostic,"WorldLobby: phase=Entry; event=Completed");
            for(int count=0;count<64;count++)
            {
                phase="LobbyRead";
                WorldLobbyDiagnostic.Report(diagnostic,"WorldLobby: phase=LobbyRead; event=Waiting");
                var packet=await connection.ReadPacketAsync(token);
                WorldLobbyDiagnostic.Report(diagnostic,$"WorldLobby: phase=LobbyRead; event=PacketReceived; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}");
                // A late preference write after character unload has no owner.
                if (WorldCharacterOptions.IsLegacyWrite(packet)||WorldCharacterOptions.IsImprovedWrite(packet))
                {
                    WorldLobbyDiagnostic.Report(diagnostic,
                        $"WorldLobby: phase=LobbyRead; event=OptionWriteConsumed; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}; persisted=false");
                    continue;
                }
                switch(packet.Opcode)
                {
                    // Native client sends one unused byte with AVATAR_LIST_REQ after
                    // returning from Zone. The roster remains bound to this World.
                    case 0x0C1F when packet.Payload.Length == 1:
                        phase="CharacterListWrite";
                        await connection.WritePacketAsync(session.BuildCharacterList(resolveProfile),token);
                        break;
                    case 0x0804 when packet.Payload.IsEmpty:
                        await connection.WritePacketAsync(new FiestaPacket(0x0805,Array.Empty<byte>()),token);
                        break;
                    case 0x0805 when packet.Payload.IsEmpty:
                        break;
                    case 0x0C18 when packet.Payload.Length == 1 && packet.Payload.Span[0] == 0:
                        reason="Logout";
                        return null;
                    // Native GAMETIME_REQ has no body. Reply with the server's
                    // local wall-clock time, not the simulation tick counter.
                    case 0x080D when packet.Payload.IsEmpty:
                        phase="GameTimeWrite";
                        await connection.WritePacketAsync(WorldCharacterOptions.GameTime(clock),token);
                        WorldLobbyDiagnostic.Report(diagnostic,"WorldLobby: phase=GameTimeWrite; event=GameTimeSent");
                        break;
                    case 0x7006 when packet.Payload.IsEmpty:
                        await connection.WritePacketAsync(WorldCharacterOptions.EncodeDefaultOption(0x7007),token);
                        break;
                    case 0x700E when packet.Payload.IsEmpty:
                        await connection.WritePacketAsync(WorldCharacterOptions.EncodeDefaultOption(0x700F),token);
                        break;
                    // Native WorldManager handles this query even without a
                    // selected character. The lobby has no active character.
                    // Do not infer the punishment state of a selected character.
                    case 0x7C06 when packet.Payload.IsEmpty:
                        phase="PrisonInfoWrite";
                        await connection.WritePacketAsync(new FiestaPacket(0x7C07,
                            new byte[]{0xB1,0x0D,0,0}),token);
                        WorldLobbyDiagnostic.Report(diagnostic,"WorldLobby: phase=PrisonInfoWrite; event=NoActiveCharacter");
                        break;
                    case 0x1401:
                        phase="CharacterCreation";
                        session.CancelWireTutorial();
                        _=await WorldCreationTransport.HandleAsync(connection,session,packet,catalog,
                            policy,allocateCharacterId,resolveMap,token);
                        break;
                    case 0x1001:
                    case 0x1111:
                        phase="CharacterSelection";
                        var reservation=await WorldSelectionTransport.HandleAsync(connection,session,packet,
                            resolveProfile,resolveLocalZonePort,token);
                        if(reservation is not null)
                        {
                            handedOff=true;
                            reason="TransferSent";
                            return new WorldLobbyEntry(session,reservation);
                        }
                        break;
                    default:
                        reason="UnexpectedPacket";
                        return null;
                }
            }
            reason="RequestLimit";
            return null;
        }
        catch(OperationCanceledException)
        {
            reason=ct.IsCancellationRequested ? "Cancelled" :
                limit.IsCancellationRequested ? "DeadlineExpired" : "SubOperationCancelled";
            throw;
        }
        catch(EndOfStreamException) { reason="PeerClosed"; throw; }
        catch(IOException) { reason="TransportError"; throw; }
        catch(System.Net.Sockets.SocketException) { reason="TransportError"; throw; }
        catch { reason="Error"; throw; }
        finally
        {
            try
            {
                if(!handedOff)
                {
                    try
                    {
                        if(resumedSession is null && session is not null && session.Close()!=Outcome.Ok)
                            throw new InvalidOperationException("World lobby session could not be closed");
                    }
                    finally { connection.Dispose(); }
                }
            }
            catch { reason="CleanupError"; throw; }
            finally
            {
                WorldLobbyDiagnostic.Report(diagnostic,$"WorldLobby: phase={phase}; end={reason}");
            }
        }
    }
}

// Fixed labels and packet metadata only; no payloads, identities or exception messages.
internal static class WorldLobbyDiagnostic
{
    internal static void Report(Action<string>? diagnostic, string message)
    {
        if(diagnostic is null) return;
        try { diagnostic(message); }
        catch(Exception ex) when(ex is not OutOfMemoryException) { }
    }
}
