using System.Security.Claims;
using Microsoft.Extensions.Options;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.ConnectedApps;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Features.Mcp;

/// <summary>What the FastEndpoints pre-processors do for the other endpoints, for authorized calls to <c>/mcp</c>, which
/// is not one of them: sets the current profile, which every query is filtered by, and limits calls per player.</summary>
public static class McpCalls
{
    public static TBuilder WithMcpCallRules<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.Add(endpoint =>
        {
            var handler = endpoint.RequestDelegate
                ?? throw new InvalidOperationException("The MCP endpoint has no handler to wrap.");
            endpoint.RequestDelegate = http => HandleAsync(http, handler);
        });
        return builder;
    }

    private static async Task HandleAsync(HttpContext http, RequestDelegate handler)
    {
        var profileId = ProfileId.From(Guid.Parse(http.User.FindFirstValue(AppKeyAuthenticationHandler.ProfileIdClaim)!));
        http.SetCurrentProfile(profileId);

        var options = http.RequestServices.GetRequiredService<IOptions<UpstreamRateLimitOptions>>().Value;
        var retryAfter = http.RequestServices.GetRequiredService<UpstreamRateLimiter>().TryAcquire(
            $"profile:{profileId}", HttpMethods.Post, "mcp", options.McpPerMinute, TimeSpan.FromMinutes(1));
        if (retryAfter is { } seconds)
        {
            await ApiProblems.WriteRateLimitedAsync(http, seconds);
            return;
        }

        await handler(http);
    }
}
