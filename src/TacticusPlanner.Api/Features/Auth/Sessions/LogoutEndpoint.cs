using FastEndpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <param name="EndSessionUrl">Where to send the browser next, so the identity provider ends its session too. Null when
/// the provider could not be reached; the planner session has ended all the same.</param>
public sealed record LogoutResponse(string? EndSessionUrl);

public sealed partial class LogoutEndpoint(
    IOptions<SignInOptions> signIn,
    IOptionsMonitor<OpenIdConnectOptions> openIdConnect,
    ILogger<LogoutEndpoint> logger
) : EndpointWithoutRequest<LogoutResponse>
{
    public override void Configure()
    {
        Post("auth/logout");
        AllowAnonymous();
        Summary(summary =>
        {
            summary.Summary = "Ends this browser's session.";
            summary.Description = "Deletes the session and its cookie; sessions on other devices keep working. Needs "
                + "credentials and the " + SessionAuthentication.RequestHeader + " header. Succeeds without a session.";
            summary.Response<LogoutResponse>(StatusCodes.Status200OK, "The session has ended.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        HttpContext.Response.Headers.CacheControl = "no-store";
        if (!signIn.Value.IsConfigured)
        {
            await Send.OkAsync(new LogoutResponse(null), ct);
            return;
        }

        var loginHint = SessionPrincipal.LoginHintOf(User);
        // Without the header another site may have sent this, and it must not sign the player out.
        if (SessionAuthentication.HasRequestHeader(HttpContext.Request))
        {
            await HttpContext.SignOutAsync(SessionAuthentication.SessionScheme);
        }

        await Send.OkAsync(new LogoutResponse(await EndSessionUrlAsync(loginHint, ct)), ct);
    }

    private async Task<string?> EndSessionUrlAsync(string? loginHint, CancellationToken ct)
    {
        var options = openIdConnect.Get(SessionAuthentication.EntraScheme);
        string? endpoint;
        try
        {
            endpoint = (await options.ConfigurationManager!.GetConfigurationAsync(ct)).EndSessionEndpoint;
        }
        catch (InvalidOperationException exception)
        {
            EndSessionUnavailable(logger, exception);
            return null;
        }

        if (string.IsNullOrEmpty(endpoint))
        {
            return null;
        }

        var parameters = new Dictionary<string, string?>
        {
            ["client_id"] = options.ClientId,
            ["post_logout_redirect_uri"] = new Uri(signIn.Value.WebAppUrl).GetLeftPart(UriPartial.Authority),
        };
        if (loginHint is not null)
        {
            // Entra then ends that account's session without asking which one.
            parameters["logout_hint"] = loginHint;
        }

        return QueryHelpers.AddQueryString(endpoint, parameters);
    }

    [LoggerMessage(EventId = 4102, Level = LogLevel.Warning, Message = "The identity provider's sign-out address could not be read.")]
    private static partial void EndSessionUnavailable(ILogger logger, Exception exception);
}
