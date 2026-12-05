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
    // One local laboratory world. Only a genuine successful security/account decision
    // on this same connection can issue a reservation. The host supplies the account ID
    // and world configuration, never the incoming client.
    public async ValueTask<bool> RunWorldSelectionAsync(FiestaConnection connection, ushort seed,
        ILoginSecuritySession? security, long accountId, LoginWorld world, ushort worldPort,
        WorldTransferStore transfers, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transfers);
        ArgumentNullException.ThrowIfNull(world);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        byte[]? pendingTicket = null;
        bool sent = false;
        string name = accountGate.AccountName;
        try
        {
            if (accountId <= 0 || name.Length > 256 || worldPort == 0)
                throw new ArgumentException("Invalid trusted laboratory configuration");
            var worlds = new[] { world };
            var list = LoginWorldList.Encode(worlds);
            if (await RunAsync(connection, seed, security, token) != LoginSessionResult.AccountVerified)
                return false;

            // This response reports the actual decision of the configured provider.
            await connection.WritePacketAsync(new FiestaPacket(0x0C05, new byte[] {1}), token);
            await connection.WritePacketAsync(list, token);
            for (int requestCount = 0; requestCount < 16; requestCount++)
            {
                var request = await connection.ReadPacketAsync(token);
                if (request.Opcode == 0x0C1B && request.Payload.IsEmpty)
                {
                    await connection.WritePacketAsync(LoginWorldList.Encode(worlds, true), token);
                    continue;
                }
                if (request.Opcode != 0x0C0B || request.Payload.Length != 1) return false;
                byte status = request.Payload.Span[0] == world.Number ? world.Status : (byte)0;
                var body = new byte[83];
                body[0] = status;
                if (status < 6)
                {
                    // Refusal never carries a usable reservation.
                    await connection.WritePacketAsync(new FiestaPacket(0x0C0C, body), token);
                    continue;
                }
                System.Text.Encoding.ASCII.GetBytes("127.0.0.1").CopyTo(body, 1);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(17), worldPort);
                pendingTicket = transfers.Issue(new WorldTransferIdentity(accountId, name, world.Number));
                pendingTicket.CopyTo(body, 19);
                await connection.WritePacketAsync(new FiestaPacket(0x0C0C, body), token);
                sent = true;
                return true;
            }
            return false;
        }
        finally
        {
            try
            {
                if (!sent && pendingTicket is not null)
                    _ = transfers.TryRedeem(pendingTicket, name, world.Number, out _);
            }
            finally
            {
                if (pendingTicket is not null)
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(pendingTicket);
                connection.Dispose();
            }
        }
    }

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
