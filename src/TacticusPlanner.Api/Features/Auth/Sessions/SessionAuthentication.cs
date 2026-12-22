using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>Names shared by the parts of cookie sign-in (<c>sign-in-sessions</c>).</summary>
public static class SessionAuthentication
{
    /// <summary>Picks <see cref="SessionScheme"/> or bearer per request; see <see cref="SelectScheme"/>.</summary>
    public const string SelectorScheme = "BearerOrSession";

    public const string SessionScheme = "Session";

    public const string EntraScheme = "Entra";

    public const string CallbackPath = "/api/v1/auth/callback";

    /// <summary>
    /// Must accompany the cookie. A page on another origin can make the browser send the cookie, but not this header:
    /// that takes a CORS preflight, which only the web app's origin passes.
    /// </summary>
    public const string RequestHeader = "X-Planner-Session";

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    /// <summary>How often a session in use is extended and its cookie sent again. Safari keeps the cookie for at most 7
    /// days, so waiting for half the lifetime (the framework's default) would sign its users out weekly.</summary>
    public static readonly TimeSpan RenewAfter = TimeSpan.FromDays(1);

    public static bool HasRequestHeader(HttpRequest request) => request.Headers.ContainsKey(RequestHeader);

    public static string SelectScheme(HttpContext context) =>
        !context.Request.Headers.ContainsKey("Authorization") && HasRequestHeader(context.Request)
            ? SessionScheme
            : JwtBearerDefaults.AuthenticationScheme;
}
