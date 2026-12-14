using System.Security.Cryptography;
using System.Text;
using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

public enum LocalAccountStatus
{
    Active,
    Blocked,
    NotLoginable
}

/// <summary>One explicitly provisioned, in-memory laboratory account. Not a public account service.</summary>
public sealed class LocalTestAccount
{
    private readonly byte[] _name;
    private readonly byte[] _salt;
    private readonly byte[] _verifier;
    private const int Iterations = 600_000;

    public LocalTestAccount(string name, ReadOnlySpan<byte> testPassword,
        LocalAccountStatus status = LocalAccountStatus.Active)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        Status = status;
        if (name.Length is < 1 or > 260 || name.Any(c => c < 0x21 || c > 0x7e))
            throw new ArgumentException("Expected a printable ASCII test account name.", nameof(name));
        if (testPassword.Length is < 1 or > 36 || testPassword.Contains((byte)0))
            throw new ArgumentException("Invalid laboratory password length or encoding.", nameof(testPassword));
        _name = Encoding.ASCII.GetBytes(name);
        _salt = RandomNumberGenerator.GetBytes(16);
        _verifier = Rfc2898DeriveBytes.Pbkdf2(testPassword, _salt, Iterations, HashAlgorithmName.SHA256, 32);
    }

    internal string AccountName => Encoding.ASCII.GetString(_name);
    internal LocalAccountStatus Status { get; }

    private static ReadOnlySpan<byte> UntilNull(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        return end < 0 ? bytes : bytes[..end];
    }

    // Structural metadata only: do not copy, decode to text, hash for logs, or
    // print any received credential bytes. This is not a second verifier.
    internal static string DescribePasswordField(FiestaPacket request)
    {
        if (request.Opcode != 0x0C5A || request.Payload.Length != 316)
            return "LoginRejected: malformed credential field";
        var field = request.Payload.Span.Slice(260, 36);
        var value = UntilNull(field);
        bool printable = !value.IsEmpty, hex = !value.IsEmpty;
        bool upper = false, lower = false, nonzeroPadding = false;
        foreach (byte b in value)
        {
            printable &= b >= 0x20 && b <= 0x7e;
            bool upperHex = b >= (byte)'A' && b <= (byte)'F';
            bool lowerHex = b >= (byte)'a' && b <= (byte)'f';
            upper |= upperHex;
            lower |= lowerHex;
            hex &= (b >= (byte)'0' && b <= (byte)'9') || upperHex || lowerHex;
        }
        foreach (byte b in field[value.Length..]) nonzeroPadding |= b != 0;
        string ascii = value.IsEmpty ? "empty" : printable ? "printable" : "non-printable";
        string hexCase = !hex ? "not-hex" : upper && lower ? "mixed" : upper ? "upper" : lower ? "lower" : "digits-only";
        string padding = value.Length == field.Length ? "none" : nonzeroPadding ? "nonzero" : "zero";
        return $"LoginRejected: password-field width={field.Length}; length={value.Length}; ascii={ascii}; hex-case={hexCase}; padding={padding}; credential redacted";
    }

    /// <summary>Checks only a decoded local fixture; no password or payload logging.</summary>
    public bool Matches(FiestaPacket request)
    {
        if (request.Opcode != 0x0C5A || request.Payload.Length != 316) return false;
        // FiestaLib User.cs: name[260], password[36], trailing application field[20].
        // NUL-terminated password field interpretation is provisional for the real client.
        var body = request.Payload.Span;
        var name = UntilNull(body[..260]);
        var password = UntilNull(body.Slice(260, 36));
        if (password.IsEmpty || name.IsEmpty) return false;
        var candidate = Rfc2898DeriveBytes.Pbkdf2(password, _salt, Iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            bool correctPassword = CryptographicOperations.FixedTimeEquals(candidate, _verifier);
            return name.SequenceEqual(_name) && correctPassword;
        }
        finally { CryptographicOperations.ZeroMemory(candidate); }
    }
}

public enum AccountGateResult
{
    Rejected,
    SecurityUnavailable,
    SecurityRejected,
    Accepted,
    Blocked,
    NotLoginable
}

/// <summary>Session decision only. Does not emit success packets or establish a session.</summary>
public sealed record RegisteredTestAccount(long Id,LocalTestAccount Account);
internal sealed record LoginAccountDecision(AccountGateResult Result,RegisteredTestAccount? Identity);

public sealed class LoginAccountGate
{
    private readonly Dictionary<string,RegisteredTestAccount> accounts;
    private readonly RegisteredTestAccount dummy;
    public LoginAccountGate(LocalTestAccount account):this(new[]{new RegisteredTestAccount(1,account)}){}
    public LoginAccountGate(IEnumerable<RegisteredTestAccount> configured)
    {
        var list=configured.ToArray();
        if(list.Length==0||list.Any(a=>a.Id<=0||a.Account.AccountName.Length>256)||
            list.Select(a=>a.Id).Distinct().Count()!=list.Length)
            throw new ArgumentException("Invalid configured account identities");
        accounts=list.ToDictionary(a=>a.Account.AccountName,StringComparer.Ordinal);
        dummy=list[0];
    }

    // CPU-bound password derivation is independent of the network read.
    // The session owns and awaits this task; no account decision grants admission alone.
    internal Task<LoginAccountDecision> CheckCredentialsAsync(FiestaPacket login,CancellationToken ct)
        =>Task.Run(()=>CheckAccount(login),ct);

    private LoginAccountDecision CheckAccount(FiestaPacket login)
    {
        if(login.Opcode!=0x0C5A||login.Payload.Length!=316)return new(AccountGateResult.Rejected,null);
        var name=login.Payload.Span[..260];int end=name.IndexOf((byte)0);
        if(end>=0)name=name[..end];
        var key=Encoding.ASCII.GetString(name);
        bool found=accounts.TryGetValue(key,out var entry);
        var candidate=entry??dummy;
        if(!candidate.Account.Matches(login)||!found)return new(AccountGateResult.Rejected,null);
        var result=candidate.Account.Status switch
        {
            LocalAccountStatus.Blocked=>AccountGateResult.Blocked,
            LocalAccountStatus.NotLoginable=>AccountGateResult.NotLoginable,
            LocalAccountStatus.Active=>AccountGateResult.Accepted,
            _=>AccountGateResult.Rejected
        };
        return new(result,result==AccountGateResult.Accepted?candidate:null);
    }

    internal static bool IsWellFormedSecurityRequest(FiestaPacket request) =>
        request.Opcode == 0x0C04 && request.Payload.Length >= 2 &&
        request.Payload.Span[0] == request.Payload.Length - 1;

    public AccountGateResult Evaluate(VersionGateResult version, FiestaPacket login,
        FiestaPacket securityRequest, Func<ReadOnlyMemory<byte>, bool>? verifySecurity)
    {
        if (version != VersionGateResult.VersionAccepted)
            return AccountGateResult.Rejected;
        if (!IsWellFormedSecurityRequest(securityRequest))
            return AccountGateResult.Rejected;
        var accountResult = CheckAccount(login).Result;
        if (accountResult == AccountGateResult.Rejected) return accountResult;
        // A genuine session-bound security provider is mandatory in a live host.
        // No provider and no default approval are shipped with this module.
        if (verifySecurity is null) return AccountGateResult.SecurityUnavailable;
        return verifySecurity(securityRequest.Payload[1..])
            ? accountResult : AccountGateResult.SecurityRejected;
    }
}
