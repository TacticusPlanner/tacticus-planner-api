using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <param name="Id">The app's id, for disconnecting it.</param>
/// <param name="Name">The app's name.</param>
/// <param name="ConnectedAt">When the player first approved it; an app approved more than once is listed once.</param>
/// <param name="LastUsedAt">To the hour.</param>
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
            summary.Description = "An app unused for 30 days has lost its access and is not listed.";
            summary.Response<IReadOnlyList<ConnectedAppResponse>>(StatusCodes.Status200OK, "The connected apps, newest first.");
            summary.Response(StatusCodes.Status404NotFound, "Connecting apps is turned off here, or the caller has no planner account yet.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        // Both queries see only the caller's connections: PlannerDbContext filters them.
        var ended = time.GetUtcNow() - AppConnection.Lifetime;
        var connections = await Resolve<PlannerDbContext>().AppConnections.AsNoTracking()
            .Where(connection => connection.LastUsedAt >= ended)
            .ToListAsync(ct);

        await Send.OkAsync(
            [
                .. ConnectedApp.All
                    .GroupJoin(connections, app => app.Id, connection => connection.AppId, (app, own) => (app, own: own.ToList()))
                    .Where(pair => pair.own.Count > 0)
                    .Select(pair => new ConnectedAppResponse(
                        pair.app.Id,
                        pair.app.Name,
                        pair.own.Min(connection => connection.CreatedAt),
                        pair.own.Max(connection => connection.LastUsedAt)))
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

        var ended = await Resolve<PlannerDbContext>().AppConnections
            .Where(connection => connection.AppId == req.Id)
            .ExecuteDeleteAsync(ct);
        if (ended > 0 && ConnectedApp.All.FirstOrDefault(app => app.Id == req.Id) is { } connectedApp)
        {
            Resolve<ProductEventReporter>().Report(profileId, new AiAppDisconnected(connectedApp.ReportedAs));
        }

        await Send.NoContentAsync(ct);
    }
}
