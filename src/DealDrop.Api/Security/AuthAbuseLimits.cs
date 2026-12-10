using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using DealDrop.Application.Accounts;

namespace DealDrop.Api.Security;

internal sealed class AuthAbuseLimits(TimeProvider clock) : IDisposable
{
    internal const int RequestBytes = 8192;
    internal const int IpLimit = 30;
    internal const int IdentifierLimit = 8;
    internal const int MaxPartitions = 4096;
    internal const int HashConcurrency = 2;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly object _sync = new();
    private readonly Dictionary<string, int> _ips = new();
    private readonly Dictionary<string, int> _identifiers = new();
    private readonly ConcurrencyLimiter _hashing = new(new ConcurrencyLimiterOptions
    {
        PermitLimit = HashConcurrency,
        QueueLimit = 0
    });
    private long? _windowStart;

    internal void CheckClient(IPAddress? address)
    {
        var key = address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4().ToString() : address?.ToString();
        Check(_ips, key ?? "unknown", IpLimit);
    }

    internal void CheckIdentifier(string? email)
    {
        var normalized = AccountValidation.NormalizeEmail(AccountValidation.RequireEmail(email));
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        Check(_identifiers, key, IdentifierLimit);
    }

    internal RateLimitLease AcquireHashSlot()
    {
        var lease = _hashing.AttemptAcquire();
        if (lease.IsAcquired)
        {
            return lease;
        }

        lease.Dispose();
        throw Limited();
    }

    private void Check(Dictionary<string, int> partitions, string key, int limit)
    {
        lock (_sync)
        {
            var now = clock.GetTimestamp();
            if (_windowStart is not { } start || clock.GetElapsedTime(start, now) >= Window)
            {
                _windowStart = now;
                _ips.Clear();
                _identifiers.Clear();
            }

            if (partitions.TryGetValue(key, out var count) ? count >= limit : partitions.Count >= MaxPartitions)
            {
                throw Limited();
            }

            partitions[key] = count + 1;
        }
    }

    private static AccountException Limited() => new("RATE_LIMIT_EXCEEDED", "Too many authentication requests");

    public void Dispose() => _hashing.Dispose();
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class PublicCredentialRequestAttribute : Attribute;
