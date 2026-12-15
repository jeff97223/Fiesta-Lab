using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

/// <summary>Session-bound security integration; no default provider is supplied.</summary>
public interface ILoginSecuritySession : ISecurityAdmissionProvider
{
    ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct);
}

public enum LoginSessionResult
{
    VersionRejected,
    SecurityUnavailable,
    AccountRejected,
    SecurityRejected,
    AccountVerified,
    InvalidRequest,
    AccountBlocked,
    AccountNotLoginable
}

/// <summary>Orchestrates a single Login connection. Does not grant world access.</summary>
public sealed class LoginSession(LoginVersionGate versionGate, LoginAccountGate accountGate,
    Action<string>? rejectionDiagnostic = null)
{
    // One local laboratory world. Only a genuine successful security/account decision
    // on this same connection can issue a reservation. The host supplies the account ID
    // and world configuration, never the incoming client.
    public ValueTask<bool> RunWorldSelectionAsync(FiestaConnection connection,ushort seed,
        ISecurityAdmissionProvider? security,long accountId,LoginWorld world,ushort worldPort,
        WorldTransferStore transfers,CancellationToken ct)
        =>RunSelectionAsync(connection,seed,security,accountId,world,worldPort,transfers,ct);

    public ValueTask<bool> RunRegisteredWorldSelectionAsync(FiestaConnection connection,ushort seed,
        ISecurityAdmissionProvider? security,LoginWorld world,ushort worldPort,
        WorldTransferStore transfers,CancellationToken ct)
        =>RunSelectionAsync(connection,seed,security,null,world,worldPort,transfers,ct);

    private async ValueTask<bool> RunSelectionAsync(FiestaConnection connection,ushort seed,
        ISecurityAdmissionProvider? security,long? legacyId,LoginWorld world,ushort worldPort,
        WorldTransferStore transfers,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transfers);
        ArgumentNullException.ThrowIfNull(world);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        byte[]? pendingTicket = null;
        bool sent = false;
        string phase = "Authentication";
        string reason = "UnexpectedError";
        string name=string.Empty;
        try
        {
            if (legacyId is <=0 || worldPort == 0)
                throw new ArgumentException("Invalid trusted laboratory configuration");
            var worlds = new[] { world };
            var list = LoginWorldList.Encode(worlds);
            var authenticated=await AuthenticateAsync(connection,seed,security,token);
            var result=authenticated.Result;
            reason = result.ToString();
            byte? refusalCode = result switch
            {
                LoginSessionResult.AccountRejected => 0x45,
                LoginSessionResult.AccountBlocked => 0x47,
                LoginSessionResult.AccountNotLoginable => 0x48,
                _ => null
            };
            if (refusalCode.HasValue)
            {
                // These outcomes are reached only after the configured security provider validates.
                await connection.WritePacketAsync(new FiestaPacket(0x0C09, new byte[] {refusalCode.Value, 0}), token);
                return false;
            }
            if(result!=LoginSessionResult.AccountVerified||authenticated.Identity is not {} identity)return false;
            name=identity.Account.AccountName;
            long accountId=legacyId??identity.Id;

            phase = "WorldSelection";
            reason = "UnexpectedError";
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
                if (request.Opcode != 0x0C0B || request.Payload.Length != 1)
                {
                    reason = $"UnexpectedPacket opcode=0x{request.Opcode:X4} length={request.Payload.Length}";
                    return false;
                }
                byte status = request.Payload.Span[0] == world.Number ? world.Status : (byte)0;
                var body = new byte[83];
                body[0] = status;
                if (status < 6)
                {
                    // Refusal never carries a usable reservation.
                    await connection.WritePacketAsync(new FiestaPacket(0x0C0C, body), token);
                    continue;
                }
                phase = "TransferWrite";
                System.Text.Encoding.ASCII.GetBytes("127.0.0.1").CopyTo(body, 1);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(17), worldPort);
                pendingTicket = transfers.Issue(new WorldTransferIdentity(accountId, name, world.Number)
                {DiagnosticSessionId=ConnectionDiagnostics.SessionId(connection)});
                pendingTicket.CopyTo(body, 19);
                await connection.WritePacketAsync(new FiestaPacket(0x0C0C, body), token);
                sent = true;
                reason = "TransferSent";
                return true;
            }
            reason = "RequestLimit";
            return false;
        }
        catch (OperationCanceledException)
        {
            reason = ct.IsCancellationRequested ? "Cancelled" :
                deadline.IsCancellationRequested ? "DeadlineExpired" : "OperationCancelled";
            throw;
        }
        catch (EndOfStreamException)
        {
            reason = "PeerClosed";
            throw;
        }
        catch (IOException)
        {
            reason = "TransportError";
            throw;
        }
        catch (System.Net.Sockets.SocketException)
        {
            reason = "TransportError";
            throw;
        }
        catch
        {
            reason = "UnexpectedError";
            throw;
        }
        finally
        {
            try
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
            catch
            {
                reason = "CleanupError";
                throw;
            }
            finally
            {
                ReportDiagnostic($"LoginSelection: phase={phase}; end={reason}");
            }
        }
    }

    private void ReportDiagnostic(string message)
    {
        if (rejectionDiagnostic is null) return;
        try { rejectionDiagnostic(message); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    public async ValueTask<LoginSessionResult> RunAsync(FiestaConnection connection,ushort seed,
        ISecurityAdmissionProvider? security,CancellationToken ct)
        =>(await AuthenticateAsync(connection,seed,security,ct)).Result;

    private async ValueTask<(LoginSessionResult Result,RegisteredTestAccount? Identity)> AuthenticateAsync(
        FiestaConnection connection,ushort seed,ISecurityAdmissionProvider? security,CancellationToken ct)
    {
        Func<CancellationToken, ValueTask<ReadOnlyMemory<byte>?>>? challenge =
            security is ILoginSecuritySession session ? token => CreateChallengeAsync(session, token) : null;
        var version = await versionGate.ExchangeAsync(connection, seed, challenge, ct);
        if (version == VersionGateResult.Rejected) return (LoginSessionResult.VersionRejected,null);
        if (version != VersionGateResult.VersionAccepted || security is null)
            return (LoginSessionResult.SecurityUnavailable,null);

        var login = await connection.ReadPacketAsync(ct);
        if (login.Opcode != 0x0C5A || login.Payload.Length != 316)
            return (LoginSessionResult.InvalidRequest,null);

        // Open/pending: account derivation and the session-bound security response
        // are independent. Await both even if either rejects; never issue a world ticket
        // or disclose the account result before the configured provider validates.
        var pending = accountGate.CheckCredentialsAsync(login, ct);
        var verification = ReadAndVerifySecurityAsync(connection, security, ct);
        await Task.WhenAll(pending, verification);
        ct.ThrowIfCancellationRequested();

        var securityResult = await verification;
        if (securityResult == AccountGateResult.Rejected)
            return (LoginSessionResult.InvalidRequest,null);
        if (securityResult != AccountGateResult.Accepted)
            return (LoginSessionResult.SecurityRejected,null);
        var decision=await pending;
        var accountResult=decision.Result;
        // Opt-in local diagnostics only after the configured provider validates.
        // Never send this metadata to the peer or change the account decision.
        if (accountResult == AccountGateResult.Rejected && rejectionDiagnostic is not null)
        {
            try { rejectionDiagnostic(LocalTestAccount.DescribePasswordField(login)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        return (accountResult switch
        {
            AccountGateResult.Accepted => LoginSessionResult.AccountVerified,
            AccountGateResult.Blocked => LoginSessionResult.AccountBlocked,
            AccountGateResult.NotLoginable => LoginSessionResult.AccountNotLoginable,
            _ => LoginSessionResult.AccountRejected
        },decision.Identity);
    }

    private static async ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(
        ILoginSecuritySession security, CancellationToken ct)
    {
        try { return await security.CreateChallengeAsync(ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static async Task<AccountGateResult> ReadAndVerifySecurityAsync(
        FiestaConnection connection, ISecurityAdmissionProvider security, CancellationToken ct)
    {
        var request = await connection.ReadPacketAsync(ct);
        if (!LoginAccountGate.IsWellFormedSecurityRequest(request))
            return AccountGateResult.Rejected;
        ct.ThrowIfCancellationRequested();
        try
        {
            return await security.ValidateSessionAsync(request.Payload[1..], ct)
                ? AccountGateResult.Accepted : AccountGateResult.SecurityRejected;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            return AccountGateResult.SecurityRejected;
        }
    }
}
