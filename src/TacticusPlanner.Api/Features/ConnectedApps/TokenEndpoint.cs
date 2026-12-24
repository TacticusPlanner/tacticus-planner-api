using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>Where an app exchanges the code from an approval for its key (<c>connected-apps</c>, OAuth 2.1). There is no
/// refresh token: the key itself lasts until the app stops using it or the player disconnects it.</summary>
public static class TokenEndpoint
{
    private const int KeySize = 32;

    public static async Task<IResult> HandleAsync(
        HttpContext http,
        ConnectCodes codes,
        PlannerDbContext db,
        TimeProvider time,
        ProductEventReporter events,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!http.Request.HasFormContentType)
        {
            return Error("invalid_request");
        }

        var form = await http.Request.ReadFormAsync(ct);
        if (form["grant_type"] != "authorization_code")
        {
            return Error("unsupported_grant_type");
        }

        if (codes.Open(form["code"].ToString()) is not { } code
            || form["client_id"] != code.ClientId
            || form["redirect_uri"] != code.RedirectUri
            || ChallengeOf(form["code_verifier"].ToString()) != code.CodeChallenge
            || ConnectedApp.All.FirstOrDefault(app => app.ClientId == code.ClientId) is not { } connectedApp)
        {
            return Error("invalid_grant");
        }

        // A new connection is rare enough, and often enough, to clear the ones that ended.
        var now = time.GetUtcNow();
        var ended = now - AppConnection.Lifetime;
        await db.AppConnections.IgnoreQueryFilters().Where(connection => connection.LastUsedAt < ended).ExecuteDeleteAsync(ct);

        var key = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(KeySize));
        db.AppConnections.Add(new AppConnection
        {
            Id = AppConnectionId.From(code.ConnectionId),
            ProfileId = ProfileId.From(code.ProfileId),
            AppId = connectedApp.Id,
            KeyHash = AppConnection.HashKey(key),
            LastUsedAt = now,
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation,
        })
        {
            // The code was used before, or the player deleted the account meanwhile.
            return Error("invalid_grant");
        }

        events.Report(ProfileId.From(code.ProfileId), new AiAppConnected(connectedApp.ReportedAs));
        return Results.Json(new Dictionary<string, string>
        {
            ["access_token"] = key,
            ["token_type"] = "Bearer",
            ["scope"] = ConnectedAppsFeature.ReadScope,
        });
    }

    private static string ChallengeOf(string verifier) =>
        Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static IResult Error(string error) =>
        Results.Json(new Dictionary<string, string> { ["error"] = error }, statusCode: StatusCodes.Status400BadRequest);
}
