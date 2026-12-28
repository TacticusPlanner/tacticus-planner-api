using Microsoft.AspNetCore.WebUtilities;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>An app's OAuth authorization request, which the web app's approval page is opened with.</summary>
/// <param name="RedirectUri">As the app wrote it; it repeats it when it collects its key.</param>
/// <param name="CodeChallenge">Proves later that whoever collects the key sent this request (PKCE).</param>
/// <param name="State">The app's own, given back unchanged.</param>
public sealed record ConnectRequest(
    ConnectedApp App, Uri ReturnAddress, string RedirectUri, string CodeChallenge, string? State)
{
    private const int S256ChallengeLength = 43;

    /// <summary>Null unless <paramref name="query"/> is a complete request of a listed app.</summary>
    public static ConnectRequest? Parse(string? query)
    {
        var parameters = QueryHelpers.ParseQuery(query);
        string Value(string name) => parameters.GetValueOrDefault(name).ToString();

        var redirectUri = Value("redirect_uri");
        var app = ConnectedApp.All.FirstOrDefault(app => app.ClientId == Value("client_id"));
        return app?.ReturnAddress(redirectUri) is { } returnAddress
            && Value("response_type") == "code"
            && Value("code_challenge_method") == "S256"
            && Value("code_challenge") is { Length: S256ChallengeLength } challenge
                ? new ConnectRequest(app, returnAddress, redirectUri, challenge, parameters.GetValueOrDefault("state"))
                : null;
    }

    /// <summary>The address that takes the player's answer to the app.</summary>
    public string AnswerWith(string name, string value)
    {
        var parameters = new Dictionary<string, string?> { [name] = value };
        if (State is not null)
        {
            parameters["state"] = State;
        }

        return QueryHelpers.AddQueryString(ReturnAddress.AbsoluteUri, parameters);
    }
}
