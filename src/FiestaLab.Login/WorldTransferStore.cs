using System.Security.Cryptography;

namespace FiestaLab.Login;

public sealed record WorldTransferIdentity(long AccountId, string AccountName, byte WorldNumber)
{
    // Server-generated correlation only; never derived from the ticket or account.
    public Guid? DiagnosticSessionId {get;init;}
}

/// <summary>In-process reservations, called only by trusted server code after authentication.
/// This is not an authentication provider; no client or socket endpoint is exposed here.</summary>
public sealed class WorldTransferStore(TimeProvider? timeProvider = null)
{
    private sealed record Reservation(WorldTransferIdentity Identity, long Created);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly object sync = new();
    private readonly Dictionary<string, Reservation> pending = new(StringComparer.Ordinal);
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    public const int TicketSize = 64;

    public byte[] Issue(WorldTransferIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (identity.AccountId <= 0 || string.IsNullOrEmpty(identity.AccountName) ||
            identity.AccountName.Length > 256 || identity.AccountName.Any(c => c < 0x21 || c > 0x7e))
            throw new ArgumentException("Invalid trusted account identity.", nameof(identity));
        lock (sync)
        {
            long now = clock.GetTimestamp();
            Purge(now);
            foreach (var old in pending.Where(x => x.Value.Identity.AccountId == identity.AccountId)
                         .Select(x => x.Key).ToArray())
                pending.Remove(old);
            // Bound the provisional single-process store.
            if (pending.Count >= 128) throw new InvalidOperationException("Transfer capacity reached.");
            byte[] ticket = RandomNumberGenerator.GetBytes(TicketSize);
            string key = Digest(ticket);
            if (!pending.TryAdd(key, new Reservation(identity, now)))
                throw new CryptographicException("Ticket collision.");
            return ticket;
        }
    }

    public bool TryRedeem(ReadOnlySpan<byte> ticket, string accountName, byte worldNumber,
        out WorldTransferIdentity? identity)
    {
        identity = null;
        if (ticket.Length != TicketSize || string.IsNullOrEmpty(accountName)) return false;
        string key = Digest(ticket);
        lock (sync)
        {
            Purge(clock.GetTimestamp());
            if (!pending.TryGetValue(key, out var reservation) ||
                reservation.Identity.WorldNumber != worldNumber ||
                !string.Equals(reservation.Identity.AccountName, accountName, StringComparison.Ordinal))
                return false;
            pending.Remove(key);
            identity = reservation.Identity;
            return true;
        }
    }

    private void Purge(long now)
    {
        foreach (var key in pending.Where(x => clock.GetElapsedTime(x.Value.Created, now) >= Lifetime)
                     .Select(x => x.Key).ToArray())
            pending.Remove(key);
    }

    private static string Digest(ReadOnlySpan<byte> ticket) =>
        Convert.ToHexString(SHA256.HashData(ticket));
}
