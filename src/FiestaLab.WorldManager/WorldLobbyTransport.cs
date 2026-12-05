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
        Func<int,ushort?> resolveLocalZonePort, CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        var token=limit.Token;
        WorldSessions.Session? session=null;
        bool handedOff=false;
        try
        {
            session=await WorldEntryTransport.AcceptAsync(connection,manager,resolveProfile,token);
            if(session is null) return null;
            for(int count=0;count<64;count++)
            {
                var packet=await connection.ReadPacketAsync(token);
                switch(packet.Opcode)
                {
                    case 0x1401:
                        session.CancelWireTutorial();
                        _=await WorldCreationTransport.HandleAsync(connection,session,packet,catalog,
                            policy,allocateCharacterId,resolveMap,token);
                        break;
                    case 0x1001:
                    case 0x1111:
                        var reservation=await WorldSelectionTransport.HandleAsync(connection,session,packet,
                            resolveProfile,resolveLocalZonePort,token);
                        if(reservation is not null)
                        {
                            handedOff=true;
                            return new WorldLobbyEntry(session,reservation);
                        }
                        break;
                    default:
                        return null;
                }
            }
            return null;
        }
        finally
        {
            if(!handedOff)
            {
                try
                {
                    if(session is not null && session.Close()!=Outcome.Ok)
                        throw new InvalidOperationException("World lobby session could not be closed");
                }
                finally { connection.Dispose(); }
            }
        }
    }
}
