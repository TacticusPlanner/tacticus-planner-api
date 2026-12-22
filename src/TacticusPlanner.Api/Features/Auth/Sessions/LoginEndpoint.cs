using FastEndpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TacticusPlanner.Api.Features.FeatureFlags;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

public sealed class LoginRequest
{
    /// <summary>Path (with query) on the web app to return to. Anything else returns to its root.</summary>
    [QueryParam]
    public string? ReturnPath { get; init; }

    /// <summary><c>login</c> asks for credentials again, <c>create</c> starts at sign-up, <c>none</c> shows nothing and
    /// succeeds only while the identity provider still knows the player. Other values are ignored.</summary>
    [QueryParam]
    public string? Prompt { get; init; }

    [QueryParam]
    public string? LoginHint { get; init; }
}

public sealed partial class LoginEndpoint(
    IOptions<SignInOptions> signIn,
    ILogger<LoginEndpoint> logger
) : Endpoint<LoginRequest>
{
    private static readonly string[] Prompts = ["login", "create", "none"];

    public override void Configure()
    {
        Get("auth/login");
        AllowAnonymous();
        this.RequireFeature(FeatureFlags.FeatureFlags.SignInSessions);
        Summary(summary =>
        {
            summary.Summary = "Starts a sign-in that ends with a session cookie.";
            summary.Description = "Navigate the browser here; it is not for fetch. The browser goes to the identity "
                + "provider and comes back to returnPath on the web app with signIn=success, cancelled, no_session or "
                + "failed, and signInCode when the provider gave an error code.";
            summary.Response(StatusCodes.Status302Found, "To the identity provider.");
            summary.Response(StatusCodes.Status404NotFound, "Signing in through the API is turned off here.");
        });
    }

    public override async Task HandleAsync(LoginRequest req, CancellationToken ct)
    {
        if (!signIn.Value.IsConfigured)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var webApp = signIn.Value.WebAppUrl;
        var prompt = Prompts.Contains(req.Prompt, StringComparer.Ordinal) ? req.Prompt : null;
        var properties = new AuthenticationProperties
        {
            RedirectUri = SignInReturn.Url(webApp, req.ReturnPath, SignInReturn.Success),
            IsPersistent = true,
            Items =
            {
                [EntraSignInEvents.ReturnPathItem] = req.ReturnPath,
                [EntraSignInEvents.PromptItem] = prompt,
            },
        };
        properties.SetParameter(OpenIdConnectParameterNames.Prompt, prompt);
        properties.SetParameter(OpenIdConnectParameterNames.LoginHint, req.LoginHint);

        try
        {
            await HttpContext.ChallengeAsync(SessionAuthentication.EntraScheme, properties);
        }
        catch (InvalidOperationException exception)
        {
            // The provider's metadata could not be read. This is a page navigation, so the web app must show it.
            ProviderUnavailable(logger, exception);
            HttpContext.Response.Redirect(SignInReturn.Url(webApp, req.ReturnPath, SignInReturn.Failed));
        }

        HttpContext.MarkResponseStart();
    }

    [LoggerMessage(EventId = 4101, Level = LogLevel.Error, Message = "The identity provider could not be reached.")]
    private static partial void ProviderUnavailable(ILogger logger, Exception exception);
}
