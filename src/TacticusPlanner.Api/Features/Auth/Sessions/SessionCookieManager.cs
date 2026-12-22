using Microsoft.AspNetCore.Authentication.Cookies;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>
/// Hides the cookie of an earlier session from the sign-in callback, so that every sign-in starts a session with a new
/// key. The cookie handler would otherwise renew the earlier session for whoever signs in, and a copy of the earlier
/// cookie would then be signed in as them.
/// </summary>
public sealed class SessionCookieManager : ICookieManager
{
    private readonly ChunkingCookieManager inner = new();

    public string? GetRequestCookie(HttpContext context, string key) =>
        context.Request.Path == SessionAuthentication.CallbackPath ? null : GetEarlierCookie(context, key);

    /// <summary>The cookie as the browser sent it, also during the callback.</summary>
    public string? GetEarlierCookie(HttpContext context, string key) => inner.GetRequestCookie(context, key);

    public void AppendResponseCookie(HttpContext context, string key, string? value, CookieOptions options) =>
        inner.AppendResponseCookie(context, key, value, options);

    public void DeleteCookie(HttpContext context, string key, CookieOptions options) =>
        inner.DeleteCookie(context, key, options);
}
