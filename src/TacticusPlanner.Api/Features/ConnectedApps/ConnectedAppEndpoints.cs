using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <param name="Id">The app's id, for disconnecting it.</param>
/// <param name="Name">The app's name.</param>
/// <param name="ConnectedAt">When the player first approved it; an app approved more than once is listed once.</param>
/// <param name="LastUsedAt">To the hour: an app in use gets a new token every hour.</param>
public sealed record ConnectedAppResponse(string Id, string Name, DateTimeOffset ConnectedAt, DateTimeOffset LastUsedAt);

public sealed class ListConnectedAppsEndpoint(TimeProvider time)
    : EndpointWithoutRequest<IReadOnlyList<ConnectedAppResponse>>
{
    public override void Configure()
    {
        Get("connected-apps");
        this.RequireConnectedApps();
        Summary(summary =>
        {
            summary.Summary = "Lists the apps that can use the caller's planner data.";
            summary.Description = "An app unused for 90 days has lost its access and is not listed.";
            summary.Response<IReadOnlyList<ConnectedAppResponse>>(StatusCodes.Status200OK, "The connected apps, newest first.");
            summary.Response(StatusCodes.Status404NotFound, "Connecting apps is turned off here, or the caller has no planner account yet.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var connections = await Resolve<PlannerDbContext>().ConnectionsOf(profileId).AsNoTracking()
            .Where(connection => connection.Tokens.Any(token =>
                token.Type == TokenTypeIdentifiers.RefreshToken && token.Status == Statuses.Valid && token.ExpirationDate > now))
            .Select(connection => new
            {
                AppId = connection.Application!.Id,
                connection.CreationDate,
                LastUsedAt = connection.Tokens.Max(token => token.CreationDate),
            })
            .ToListAsync(ct);

        await Send.OkAsync(
            [
                .. connections
                    .Join(ConnectedApp.All, connection => connection.AppId, app => app.Id, (connection, app) => (connection, app))
                    .GroupBy(pair => pair.app, pair => pair.connection)
                    .Select(group => new ConnectedAppResponse(
                        group.Key.Id,
                        group.Key.Name,
                        new DateTimeOffset(group.Min(connection => connection.CreationDate)!.Value),
                        new DateTimeOffset(group.Max(connection => connection.LastUsedAt)!.Value)))
                    .OrderByDescending(app => app.ConnectedAt),
            ],
            ct);
    }
}

public sealed class DisconnectAppRequest
{
    /// <summary>The app's id, from the list.</summary>
    [RouteParam]
    public string Id { get; init; } = string.Empty;
}

public sealed class DisconnectAppEndpoint : Endpoint<DisconnectAppRequest>
{
    public override void Configure()
    {
        Delete("connected-apps/{id}");
        this.RequireConnectedApps();
        Summary(summary =>
        {
            summary.Summary = "Disconnects an app from the caller's planner data.";
            summary.Description = "The app's next call is refused. Succeeds when the app is not connected.";
            summary.Response(StatusCodes.Status204NoContent, "The app is not connected.");
            summary.Response(StatusCodes.Status404NotFound, "Connecting apps is turned off here, or the caller has no planner account yet.");
        });
    }

    public override async Task HandleAsync(DisconnectAppRequest req, CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        await Resolve<PlannerDbContext>().ConnectionsOf(profileId)
            .Where(connection => connection.Application!.Id == req.Id)
            .ExecuteDeleteAsync(ct);
        await Send.NoContentAsync(ct);
    }
}

public static class ConnectionQueries
{
    /// <summary>A player's connections: one per approval. Deleting one deletes its tokens.</summary>
    public static IQueryable<OpenIddictEntityFrameworkCoreAuthorization> ConnectionsOf(
        this PlannerDbContext db, ProfileId profileId)
    {
        var subject = profileId.Value.ToString();
        return db.Set<OpenIddictEntityFrameworkCoreAuthorization>().Where(connection => connection.Subject == subject);
    }
}
