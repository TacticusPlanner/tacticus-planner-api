namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>
/// The app registration the API signs players in with (<c>sign-in-sessions</c>): the web app's (SPA) registration, so
/// the access token it is issued has the same <c>sub</c> the browser's has. Profiles are keyed by it. Without
/// <see cref="ClientId"/> or <see cref="ClientSecret"/> the API accepts bearer tokens only.
/// </summary>
public sealed class SignInOptions
{
    public const string SectionName = "SignIn";

    public const string ValidationFailureMessage =
        "SignIn:ApiScope, and absolute SignIn:ApiBaseUrl and SignIn:WebAppUrl, are required when SignIn:ClientId and "
        + "SignIn:ClientSecret are set.";

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>The API's delegated scope, <c>api://…/access_as_user</c>.</summary>
    public string ApiScope { get; set; } = string.Empty;

    /// <summary>This API's public address. Behind the ingress the request's own scheme is http, so the redirect URI
    /// cannot be built from it.</summary>
    public string ApiBaseUrl { get; set; } = string.Empty;

    /// <summary>The web app's origin: the only place a sign-in returns to.</summary>
    public string WebAppUrl { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public bool IsValid() =>
        !IsConfigured
        || (!string.IsNullOrWhiteSpace(ApiScope)
            && Uri.TryCreate(ApiBaseUrl, UriKind.Absolute, out _)
            && Uri.TryCreate(WebAppUrl, UriKind.Absolute, out _));
}
