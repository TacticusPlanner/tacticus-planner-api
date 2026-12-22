using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using OidcTokenValidatedContext = Microsoft.AspNetCore.Authentication.OpenIdConnect.TokenValidatedContext;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>The planner's part of the OpenID Connect round trip (<c>sign-in-sessions</c>): the public redirect address,
/// the session's identity, and sending every outcome back to the web app.</summary>
public sealed partial class EntraSignInEvents(
    IOptions<SignInOptions> signIn,
    IOptionsMonitor<JwtBearerOptions> bearerOptions,
    IOptionsMonitor<CookieAuthenticationOptions> cookieOptions,
    SessionCookieManager cookies,
    ITicketStore sessions,
    ILogger<EntraSignInEvents> logger
) : OpenIdConnectEvents
{
    public const string ReturnPathItem = "returnPath";
    public const string PromptItem = "prompt";

    /// <summary>The cookie handler's own name for the claim that holds the session's key in the cookie.</summary>
    private const string SessionKeyClaim = "Microsoft.AspNetCore.Authentication.Cookies-SessionId";

    public override Task RedirectToIdentityProvider(RedirectContext context)
    {
        // Behind the ingress the request says http and may name an internal host.
        context.ProtocolMessage.RedirectUri =
            new Uri(new Uri(signIn.Value.ApiBaseUrl), SessionAuthentication.CallbackPath).AbsoluteUri;
        context.ProtocolMessage.LoginHint = context.Properties.GetParameter<string>(OpenIdConnectParameterNames.LoginHint);
        return Task.CompletedTask;
    }

    public override async Task TokenValidated(OidcTokenValidatedContext context)
    {
        var bearer = bearerOptions.Get(JwtBearerDefaults.AuthenticationScheme);
        var parameters = bearer.TokenValidationParameters.Clone();
        parameters.ConfigurationManager = bearer.ConfigurationManager as BaseConfigurationManager
            ?? throw new InvalidOperationException("Bearer authentication has no signing keys to validate against.");

        var result = await bearer.TokenHandlers.First()
            .ValidateTokenAsync(context.TokenEndpointResponse?.AccessToken, parameters);
        if (!result.IsValid)
        {
            context.Fail(new InvalidOperationException("The access token is not valid for this API.", result.Exception));
            return;
        }

        if (!AuthorizationPolicies.GrantsAccessAsUser(result.ClaimsIdentity.Claims))
        {
            context.Fail("The access token does not grant access to this API.");
            return;
        }

        var principal = SessionPrincipal.Create(result.ClaimsIdentity, context.Principal!);
        if (principal.FindFirst("sub") is null || SessionPrincipal.AccountOf(principal) is null)
        {
            context.Fail("The access token does not identify the player.");
            return;
        }

        context.Principal = principal;
    }

    /// <summary>Starts the session here rather than leaving it to the handler, which would answer a failure to save it
    /// with an error page at the API's address.</summary>
    public override async Task TicketReceived(TicketReceivedContext context)
    {
        context.HandleResponse();
        try
        {
            await context.HttpContext.SignInAsync(
                SessionAuthentication.SessionScheme, context.Principal!, context.Properties);
        }
        catch (Exception exception) when (!context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            ReturnToWebApp(context.HttpContext, context.Properties, error: null, exception);
            return;
        }

        await EndEarlierSessionAsync(context.HttpContext);
        context.Response.Redirect(context.ReturnUri!);
    }

    public override Task AccessDenied(AccessDeniedContext context)
    {
        ReturnToWebApp(context.HttpContext, context.Properties, "access_denied", failure: null);
        context.HandleResponse();
        return Task.CompletedTask;
    }

    public override Task RemoteFailure(RemoteFailureContext context)
    {
        ReturnToWebApp(
            context.HttpContext, context.Properties, context.Request.Query["error"].FirstOrDefault(), context.Failure);
        context.HandleResponse();
        return Task.CompletedTask;
    }

    /// <summary>The browser's cookie now names the new session, so nobody could sign out of the earlier one.</summary>
    private async Task EndEarlierSessionAsync(HttpContext context)
    {
        var options = cookieOptions.Get(SessionAuthentication.SessionScheme);
        var cookie = cookies.GetEarlierCookie(context, options.Cookie.Name!);
        if (options.TicketDataFormat.Unprotect(cookie)?.Principal.FindFirstValue(SessionKeyClaim) is not { } key)
        {
            return;
        }

        try
        {
            await sessions.RemoveAsync(key);
        }
        catch (Exception exception) when (SessionTicketStore.IsDatabaseFailure(exception))
        {
            // It still belongs to whoever started it, and ends by itself.
            EarlierSessionKept(logger, exception);
        }
    }

    /// <summary>Errors come back in the callback's query, or on the failure when redeeming the code was refused.</summary>
    private void ReturnToWebApp(
        HttpContext context, AuthenticationProperties? properties, string? error, Exception? failure)
    {
        string? returnPath = null;
        string? prompt = null;
        properties?.Items.TryGetValue(ReturnPathItem, out returnPath);
        properties?.Items.TryGetValue(PromptItem, out prompt);

        var description = context.Request.Query["error_description"].FirstOrDefault();
        if (error is null && failure?.Data["error"] is string redemptionError)
        {
            error = redemptionError;
            description = failure.Data["error_description"] as string;
        }

        var outcome = SignInReturn.OutcomeOf(error, prompt);
        var code = SignInReturn.CodeOf(error, description);
        if (outcome == SignInReturn.Failed)
        {
            // A provider error's text can name the player, so only its code is logged.
            SignInFailed(logger, code, error is null ? failure : null);
        }

        context.Response.Redirect(SignInReturn.Url(signIn.Value.WebAppUrl, returnPath, outcome, code));
    }

    [LoggerMessage(EventId = 4100, Level = LogLevel.Warning, Message = "Sign-in failed: {Code}.")]
    private static partial void SignInFailed(ILogger logger, string? code, Exception? exception);

    [LoggerMessage(EventId = 4105, Level = LogLevel.Warning, Message = "The session replaced by a sign-in could not be deleted.")]
    private static partial void EarlierSessionKept(ILogger logger, Exception exception);
}
