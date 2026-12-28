using TacticusPlanner.Api.Features.Analytics;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>An AI app that may ask players to connect it (<c>connected-apps</c>).</summary>
/// <param name="Id">Our own id, in the database and in the contract. Never changes.</param>
/// <param name="Name">What the player calls it.</param>
/// <param name="ClientId">The address of the client metadata document its vendor publishes, which is what the app
/// identifies itself with. The API never downloads it: check it by hand when adding an app.</param>
/// <param name="RedirectUris">Where it may be sent back to, from that document.</param>
/// <param name="ReportedAs">What analytics calls it.</param>
/// <param name="AnyPort">It runs on the player's computer and listens on a port of its choice, which
/// <paramref name="RedirectUris"/> leave out.</param>
public sealed record ConnectedApp(
    string Id, string Name, string ClientId, IReadOnlyList<string> RedirectUris, AiApp ReportedAs, bool AnyPort = false)
{
    /// <summary>Every app that may connect. Taking one off also ends its connections.</summary>
    public static IReadOnlyList<ConnectedApp> All { get; } =
    [
        new(
            "claude",
            "Claude",
            "https://claude.ai/oauth/mcp-oauth-client-metadata",
            ["https://claude.ai/api/mcp/auth_callback"],
            AiApp.Claude),
        new(
            "claude-code",
            "Claude Code",
            "https://claude.ai/oauth/claude-code-client-metadata",
            ["http://localhost/callback", "http://127.0.0.1/callback"],
            AiApp.ClaudeCode,
            AnyPort: true),
    ];

    /// <summary>The address to send the browser back to, or null when <paramref name="redirectUri"/> is not one of the
    /// app's. Always one we built or listed, never the text of the request.</summary>
    public Uri? ReturnAddress(string redirectUri)
    {
        if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var address))
        {
            return null;
        }

        var listed = AnyPort ? new UriBuilder(address) { Port = -1 }.Uri : address;
        return RedirectUris.Contains(listed.AbsoluteUri) ? address : null;
    }
}
