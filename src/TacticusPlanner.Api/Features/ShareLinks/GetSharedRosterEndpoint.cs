using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.LegendaryEventPlans;
using TacticusPlanner.Api.Features.RosterSnapshots;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.ShareLinks;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.ShareLinks;

/// <summary>The public read of a roster link: the owner's live synced roster, in-game name and sync time only.</summary>
public sealed class GetSharedRosterEndpoint : EndpointWithoutRequest<SharedRosterResponse>
{
    public const string Route = "shared/roster/{token}";

    public override void Configure()
    {
        Get(Route);
        AllowAnonymous();
        Summary(summary =>
        {
            summary.Summary = "Reads a roster shared by link. No sign-in needed.";
            summary.Description = "Returns the owner's current synced characters and MoWs, in-game name and last sync "
                + "time, and nothing else. Every answer is Cache-Control: no-store and X-Robots-Tag: noindex.";
            summary.Response<SharedRosterResponse>(StatusCodes.Status200OK);
            summary.Response(StatusCodes.Status404NotFound,
                "The token is malformed, belongs to no roster link (never made, replaced or turned off), or its owner has no player data.");
            summary.Response(StatusCodes.Status429TooManyRequests, PublicShareReads.RateLimitDescription);
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!await PublicShareReads.BeginAsync(HttpContext, Route))
            return;

        var token = HttpContext.GetRouteValue("token")?.ToString();
        if (await Resolve<ShareLinkService>().ResolveAsync(token, ShareLinkKind.Roster, ct) is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        // IgnoreQueryFilters: the reader is anonymous or another profile. Only the roster columns are read.
        var stored = await Resolve<PlannerDbContext>().PlayerDataSnapshots.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.Id == profileId)
            .Select(entity => new { entity.PlayerDetails.Name, entity.SyncedAt, entity.Characters, entity.Mows })
            .FirstOrDefaultAsync(ct);
        if (stored is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var roster = RosterSnapshotFactory.Create(stored.Characters, stored.Mows, stored.SyncedAt);
        await Send.OkAsync(new SharedRosterResponse(stored.Name, stored.SyncedAt, RosterSnapshotResponse.From(roster)), ct);
    }
}
