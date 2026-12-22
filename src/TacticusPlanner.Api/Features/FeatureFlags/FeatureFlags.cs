namespace TacticusPlanner.Api.Features.FeatureFlags;

/// <summary>
/// Names of the feature flags the API itself checks. Unfinished work merged to <c>main</c> stays dark behind one
/// of these until it is ready: staging and production turn it on in their Azure App Configuration store. A flag
/// the web app alone checks needs no entry here, only configuration.
/// </summary>
/// <remarks>
/// Delete a flag, its checks, and its configuration once the feature has shipped everywhere.
/// </remarks>
public static class FeatureFlags
{
    /// <summary>New sign-ins go through the API and get a session (<c>sign-in-sessions</c>). Off, they stay in the
    /// browser; sessions already started keep working. Needs the <c>SignIn</c> settings.</summary>
    public const string SignInSessions = "SignInSessions";

    /// <summary>Players can connect AI apps such as Claude, and those can call the MCP server (<c>connected-apps</c>,
    /// <c>mcp-server</c>). Off, connected apps get 404 and work again once it is back on. Needs the <c>SignIn</c>
    /// settings.</summary>
    public const string ConnectedApps = "ConnectedApps";
}
