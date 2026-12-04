using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

/// <summary>Session-bound security integration; no default provider is supplied.</summary>
public interface ILoginSecuritySession
{
    ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct);
    bool VerifyResponse(ReadOnlyMemory<byte> response);
}

public enum LoginSessionResult
{
    VersionRejected,
    SecurityUnavailable,
    AccountRejected,
    SecurityRejected,
    AccountVerified
}

/// <summary>Orchestrates a single Login connection. Does not grant world access.</summary>
public sealed class LoginSession(LoginVersionGate versionGate, LoginAccountGate accountGate)
{
    public async ValueTask<LoginSessionResult> RunAsync(FiestaConnection connection, ushort seed,
        ILoginSecuritySession? security, CancellationToken ct)
    {
        Func<CancellationToken, ValueTask<ReadOnlyMemory<byte>?>>? challenge =
            security is null ? null : security.CreateChallengeAsync;
        var version = await versionGate.ExchangeAsync(connection, seed, challenge, ct);
        if (version == VersionGateResult.Rejected) return LoginSessionResult.VersionRejected;
        if (version != VersionGateResult.VersionAccepted || security is null)
            return LoginSessionResult.SecurityUnavailable;

        var login = await connection.ReadPacketAsync(ct);
        if (login.Opcode != 0x0C5A || login.Payload.Length != 316)
            return LoginSessionResult.AccountRejected;
        var request = await connection.ReadPacketAsync(ct);
        return accountGate.Evaluate(version, login, request, security.VerifyResponse) switch
        {
            AccountGateResult.Accepted => LoginSessionResult.AccountVerified,
            AccountGateResult.SecurityRejected => LoginSessionResult.SecurityRejected,
            AccountGateResult.SecurityUnavailable => LoginSessionResult.SecurityUnavailable,
            _ => LoginSessionResult.AccountRejected
        };
    }
}
