using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;

namespace TacticusPlanner.Api.Features.ShareLinks;

/// <summary>
/// What every public share read does before its own lookup (<c>share-links</c>): marks the answer not cacheable and
/// not indexable, then counts the request against the per-client-IP limit.
/// </summary>
public static class PublicShareReads
{
    public const string RateLimitDescription = "Too many public share reads from this client; see Retry-After.";

    /// <summary>Sets the headers and checks the limit. False when the 429 has been written and the endpoint must
    /// stop.</summary>
    public static async Task<bool> BeginAsync(HttpContext http, string endpoint)
    {
        // no-store so turning a link off takes effect at once; noindex so a link posted publicly is not indexed.
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Robots-Tag"] = "noindex";

        var permits = http.RequestServices.GetRequiredService<IOptions<ShareLinkOptions>>().Value.PublicReadsPerMinute;
        var retryAfter = http.RequestServices.GetRequiredService<UpstreamRateLimiter>().TryAcquire(
            $"ip:{ClientIp(http)}", http.Request.Method, endpoint, permits, TimeSpan.FromMinutes(1));
        if (retryAfter is not { } seconds)
            return true;

        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        await ApiProblems.WriteAsync(
            http, StatusCodes.Status429TooManyRequests, detail: $"Too many requests. Try again in {seconds} seconds.");
        return false;
    }

    /// <summary>The rightmost <c>X-Forwarded-For</c> entry (the one the Container Apps ingress appends, which a client
    /// cannot forge), or the connection's remote address without one.</summary>
    public static string ClientIp(HttpContext http) =>
        RightmostForwardedFor(http.Request.Headers["X-Forwarded-For"])
        ?? http.Connection.RemoteIpAddress?.ToString()
        ?? "unknown";

    internal static string? RightmostForwardedFor(StringValues values)
    {
        for (var index = values.Count - 1; index >= 0; index--)
        {
            var entries = (values[index] ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (entries.Length == 0)
                continue;

            var last = entries[^1];
            // The ingress may add a port ("1.2.3.4:5678", "[::1]:5678"); IPEndPoint parses both with and without one.
            return IPEndPoint.TryParse(last, out var endPoint) ? endPoint.Address.ToString() : last;
        }

        return null;
    }
}
