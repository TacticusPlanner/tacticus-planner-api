using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>Accepts the key of a connected app on <c>/mcp</c> (<c>connected-apps</c>). Every call looks it up, so a
/// disconnected app is refused on its next one.</summary>
public sealed class AppKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    PlannerDbContext db,
    TimeProvider time,
    IOptions<SignInOptions> signIn
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AppKey";

    /// <summary>Holds the id of the profile the app was connected to.</summary>
    public const string ProfileIdClaim = "profile_id";

    /// <summary>Holds the <see cref="ConnectedApp.Id"/> of the app.</summary>
    public const string AppIdClaim = "app_id";

    private const string Prefix = "Bearer ";

    /// <summary>How exact <see cref="AppConnection.LastUsedAt"/> is.</summary>
    private static readonly TimeSpan RecordUseAfter = TimeSpan.FromHours(1);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var hash = AppConnection.HashKey(header[Prefix.Length..].Trim());
        var now = time.GetUtcNow();
        var ended = now - AppConnection.Lifetime;
        // The player is not known yet, so the query filter would hide every row.
        var stored = db.AppConnections.IgnoreQueryFilters().Where(connection => connection.KeyHash == hash);
        var found = await stored
            .Where(connection => connection.LastUsedAt >= ended)
            .Select(connection => new { connection.ProfileId, connection.AppId, connection.LastUsedAt })
            .FirstOrDefaultAsync(Context.RequestAborted);
        if (found is null || ConnectedApp.All.All(app => app.Id != found.AppId))
        {
            return AuthenticateResult.Fail("Unknown or ended connection.");
        }

        if (now - found.LastUsedAt >= RecordUseAfter)
        {
            await stored.ExecuteUpdateAsync(
                setters => setters.SetProperty(connection => connection.LastUsedAt, now), Context.RequestAborted);
        }

        var identity = new ClaimsIdentity(
            [new Claim(ProfileIdClaim, found.ProfileId.Value.ToString()), new Claim(AppIdClaim, found.AppId)], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    /// <summary>Tells the app where to read how to connect.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate =
            $"Bearer resource_metadata=\"{signIn.Value.ApiAddress(ConnectedAppsFeature.ResourceMetadataPath)}\"";
        return Task.CompletedTask;
    }
}
