using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Domain.ConnectedApps;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>
/// Where an app sends the player's browser (<c>connected-apps</c>). OpenIddict has already refused an unlisted app, a
/// wrong redirect address and a missing challenge, so what gets here only needs the player's answer: without one the
/// browser goes to the web app's approval page, which sends it back with one.
/// </summary>
public static class AuthorizeEndpoint
{
    /// <summary>Spent and expired tokens are kept this long, so that a stolen refresh token used again is noticed.</summary>
    private static readonly TimeSpan KeepSpentTokens = TimeSpan.FromDays(14);

    public static async Task<IResult> HandleAsync(
        HttpContext http,
        ConnectRequests requests,
        IOptions<SignInOptions> signIn,
        IOpenIddictTokenManager tokens,
        IOpenIddictAuthorizationManager authorizations,
        TimeProvider time)
    {
        http.Response.Headers.CacheControl = "no-store";
        var query = ConnectRequests.QueryOf(http.Request);
        if (requests.OpenAnswer(http.Request.Query[ConnectRequests.ApprovalParameter], query) is not { } answer)
        {
            return Results.Redirect(QueryHelpers.AddQueryString(
                new Uri(new Uri(signIn.Value.WebAppUrl), "/connect").AbsoluteUri, "request", requests.SealRequest(query)));
        }

        if (!answer.Approved)
        {
            return Results.Forbid(
                new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.AccessDenied,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The player declined.",
                }),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        // A new connection is rare enough, and often enough, to clear old rows here.
        var threshold = time.GetUtcNow() - KeepSpentTokens;
        await tokens.PruneAsync(threshold, http.RequestAborted);
        await authorizations.PruneAsync(threshold, http.RequestAborted);

        // The profile rather than the identity provider's subject: an app acts on a planner profile and nothing else.
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        identity.SetClaim(Claims.Subject, answer.ProfileId.Value.ToString());
        identity.SetScopes(ConnectedAppScopes.Read, Scopes.OfflineAccess);
        identity.SetResources(signIn.Value.McpAddress());
        return Results.SignIn(
            new ClaimsPrincipal(identity),
            authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
