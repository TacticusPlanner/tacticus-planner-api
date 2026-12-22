using System.Security.Claims;
using System.Text.RegularExpressions;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>What a session knows about the player (<c>sign-in-sessions</c>): the claims a bearer token gives the
/// endpoints, plus the ID token's display fields for the web app.</summary>
public static partial class SessionPrincipal
{
    private const string Email = "email";
    private const string LoginHint = "login_hint";
    private const string IdentityProvider = "idp";
    private const string Username = "preferred_username";

    private static readonly string[] AccessTokenClaims = ["iss", "sub", "oid", "tid", "scp", "name"];
    private static readonly string[] IdTokenClaims = [Email, LoginHint, IdentityProvider];

    /// <summary>
    /// <paramref name="accessToken"/> decides who the player is: <c>sub</c> differs per audience, and profiles are keyed
    /// by the one in the API's own token. The ID token never supplies an identity claim.
    /// </summary>
    public static ClaimsPrincipal Create(ClaimsIdentity accessToken, ClaimsPrincipal idToken)
    {
        // Entra may leave the username out of an access token. It only labels the account, so either token will do.
        var username = accessToken.FindFirst(Username) ?? idToken.FindFirst(Username);
        var claims = AccessTokenClaims.SelectMany(accessToken.FindAll)
            .Concat(username is null ? [] : [username])
            .Concat(IdTokenClaims.SelectMany(idToken.FindAll))
            .Select(claim => new Claim(claim.Type, claim.Value));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, SessionAuthentication.SessionScheme, "name", "roles"));
    }

    /// <summary>The account to show, or null when the request was not authenticated by a session.</summary>
    public static SessionAccountResponse? AccountOf(ClaimsPrincipal user)
    {
        if (user.Identity is not { IsAuthenticated: true, AuthenticationType: SessionAuthentication.SessionScheme }
            || user.FindFirstValue("oid") is not { } objectId
            || user.FindFirstValue("tid") is not { } tenantId)
        {
            return null;
        }

        // Entra names a federated (Google) user `<object id>@<tenant domain>`, and does not always send `idp`.
        var username = user.FindFirstValue(Username) ?? string.Empty;
        var signInMethod = user.FindFirstValue(IdentityProvider) == "google.com" || GeneratedUsername().IsMatch(username)
            ? SessionSignInMethod.Google
            : SessionSignInMethod.Email;
        var email = user.FindFirstValue(Email);
        if (string.IsNullOrEmpty(email))
        {
            email = signInMethod == SessionSignInMethod.Email && username.Length > 0 ? username : null;
        }

        return new SessionAccountResponse($"{objectId}.{tenantId}", objectId, username, email, signInMethod);
    }

    public static string? LoginHintOf(ClaimsPrincipal user) => user.FindFirstValue(LoginHint);

    [GeneratedRegex(@"^[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}@", RegexOptions.IgnoreCase)]
    private static partial Regex GeneratedUsername();
}
