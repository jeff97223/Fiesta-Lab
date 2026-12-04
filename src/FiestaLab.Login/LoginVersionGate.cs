using System.Buffers.Binary;
using System.Text;
using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

public enum VersionGateResult
{
    Rejected,
    SecurityUnavailable,
    VersionAccepted
}

/// <summary>First Login exchange. Not an account authentication decision.</summary>
public sealed class LoginVersionGate
{
    private readonly byte[] _expectedVersion;

    public LoginVersionGate(string expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(expectedVersion);
        if (expectedVersion.Length is < 1 or > 64 ||
            expectedVersion.Any(c => c < 0x21 || c > 0x7e))
            throw new ArgumentException("Expected version must be 1..64 printable ASCII characters.", nameof(expectedVersion));
        _expectedVersion = Encoding.ASCII.GetBytes(expectedVersion);
    }

    // M026: the seed and exact version match were observed with the real client.
    public static FiestaPacket Seed(ushort seed)
    {
        byte[] body = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body, seed);
        return new FiestaPacket(0x0807, body);
    }

    public bool Matches(FiestaPacket packet)
    {
        if (packet.Opcode != 0x0C65 || packet.Payload.Length != 64) return false;
        var body = packet.Payload.Span;
        int end = body.IndexOf((byte)0);
        return (end < 0 ? body : body[..end]).SequenceEqual(_expectedVersion);
    }

    // Source contract: FiestaLib User.cs, RIGHTVERSION_CHECK_ACK.
    // The caller must supply legitimate, session-specific security material.
    // No default key or disabled-security fallback is provided.
    public async ValueTask<VersionGateResult> ExchangeAsync(
        FiestaConnection connection, ushort seed,
        Func<CancellationToken, ValueTask<ReadOnlyMemory<byte>?>>? securityChallenge,
        CancellationToken ct)
    {
        await connection.WritePacketAsync(Seed(seed), ct);
        var request = await connection.ReadPacketAsync(ct);
        if (!Matches(request)) return VersionGateResult.Rejected;
        if (securityChallenge is null) return VersionGateResult.SecurityUnavailable;
        var challenge = await securityChallenge(ct);
        if (!challenge.HasValue || challenge.Value.Length is < 1 or > 255)
            return VersionGateResult.SecurityUnavailable;

        byte[] payload = new byte[1 + challenge.Value.Length];
        payload[0] = (byte)challenge.Value.Length;
        challenge.Value.CopyTo(payload.AsMemory(1));
        await connection.WritePacketAsync(new FiestaPacket(0x0C67, payload), ct);
        return VersionGateResult.VersionAccepted;
    }
}
