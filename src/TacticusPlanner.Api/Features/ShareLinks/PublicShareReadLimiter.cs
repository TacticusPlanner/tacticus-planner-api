using System.Net;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace TacticusPlanner.Api.Features.ShareLinks;

/// <summary>
/// The per-client limit on public share reads (<c>share-links</c>): a fixed window of
/// <see cref="ShareLinkOptions.PublicReadsPerMinute"/> per client per minute, per API replica. Kept apart from the
/// upstream limiter so anonymous traffic never contends with the signed-in per-profile limits; idle partitions are
/// dropped by the partitioned limiter itself.
/// </summary>
public sealed class PublicShareReadLimiter : IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly PartitionedRateLimiter<string> limiter;

    public PublicShareReadLimiter(IOptions<ShareLinkOptions> options)
    {
        var permits = options.Value.PublicReadsPerMinute;
        limiter = PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = Window,
                QueueLimit = 0,
                AutoReplenishment = true,
            }));
    }

    /// <summary>Takes one permit for <paramref name="clientKey"/>. Null when granted, otherwise the seconds until the
    /// window resets (at least 1).</summary>
    public int? TryAcquire(string clientKey)
    {
        using var lease = limiter.AttemptAcquire(clientKey);
        if (lease.IsAcquired)
            return null;

        return lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : (int)Window.TotalSeconds;
    }

    /// <summary>What a client is counted by: an IPv4 address (an IPv4-mapped IPv6 address counts as its IPv4
    /// address), or an IPv6 address's /64 prefix, since one IPv6 host usually owns a whole /64 and could otherwise
    /// take a fresh allowance from each address.</summary>
    public static string ClientKey(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
            return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    public void Dispose() => limiter.Dispose();
}
