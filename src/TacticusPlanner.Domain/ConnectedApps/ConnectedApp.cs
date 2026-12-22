namespace TacticusPlanner.Domain.ConnectedApps;

/// <summary>An AI app that may ask players to connect it (<c>connected-apps</c>).</summary>
/// <param name="Id">Our own id, in the database and in the contract. Never changes.</param>
/// <param name="Name">What the player calls it.</param>
/// <param name="ClientId">The address of the client metadata document its vendor publishes, which is what the app
/// identifies itself with. The API never downloads it: check it by hand when adding an app.</param>
/// <param name="RunsOnPlayersComputer">Its redirect addresses are loopback ones and match on any port.</param>
/// <param name="RedirectUris">Where it may be sent back to, from that document.</param>
public sealed record ConnectedApp(
    string Id,
    string Name,
    string ClientId,
    bool RunsOnPlayersComputer,
    IReadOnlyList<string> RedirectUris)
{
    /// <summary>Every app that may connect. A change here needs a migration: the list is stored with the
    /// connections.</summary>
    public static IReadOnlyList<ConnectedApp> All { get; } =
    [
        new(
            "claude",
            "Claude",
            "https://claude.ai/oauth/mcp-oauth-client-metadata",
            RunsOnPlayersComputer: false,
            ["https://claude.ai/api/mcp/auth_callback"]),
        new(
            "claude-code",
            "Claude Code",
            "https://claude.ai/oauth/claude-code-client-metadata",
            RunsOnPlayersComputer: true,
            ["http://localhost/callback", "http://127.0.0.1/callback"]),
    ];
}
