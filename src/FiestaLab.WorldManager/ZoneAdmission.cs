using System.Net.Sockets;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

/// <summary>Expected identity from trusted World state, not evidence of the Zone peer's identity.</summary>
public sealed record ZoneAdmissionContext(long AccountId, byte WorldNumber, int CharacterId, int MapId);

/// <summary>
/// Trusted operator-supplied independent authenticator, instantiated once per accepted Zone peer.
/// Establish the identity of this exact connection and bind it to the expected reservation using
/// a genuine authentication mechanism. Login success, a loopback address, map-login fields and
/// game-data checksums are not proof of peer identity. Return null if verification is unavailable,
/// fails or is ambiguous. A non-null result must be the authenticated transport on this peer,
/// with its established framing state; ownership of that transport passes to the host.
/// Respect cancellation, do not consume the subsequent map-entry request, and clean up on failure.
/// This interface supplies no authentication mechanism or default acceptance.
/// </summary>
public interface IZoneAdmissionProvider
{
    ValueTask<FiestaConnection?> AuthenticateAsync(TcpClient peer, ZoneAdmissionContext expected,
        CancellationToken ct);
}

// Optional backward-compatible extension for permanent multi-session listeners.
// The provider independently authenticates this exact peer and returns its
// established identity; the host then matches an active World reservation.
// Implementations must not use unverified map-login fields as proof.
public sealed record RoutedZoneAdmission(ZoneAdmissionContext Identity,FiestaConnection Transport);
public interface IRoutedZoneAdmissionProvider : IZoneAdmissionProvider
{
    ValueTask<RoutedZoneAdmission?> AuthenticateRoutedAsync(TcpClient peer,CancellationToken ct);
}
