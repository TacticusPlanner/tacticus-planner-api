using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>What loading the history did.</summary>
/// <param name="Loaded">The seasons read from Tacticus and stored as summaries, newest first.</param>
/// <param name="NotFound">The seasons Tacticus no longer serves, skipped.</param>
/// <param name="FailedAt">The season whose read failed and stopped the loading; null when it finished.</param>
/// <param name="FailureIssueCode">Why it stopped: <c>guildRaidTokenRejected</c>, <c>tacticusUnavailable</c> (an
/// unreadable answer) or <c>tacticusUnreachable</c>; null when it finished.</param>
public sealed record GuildRaidHistoryLoadResponse(
    IReadOnlyList<int> Loaded, IReadOnlyList<int> NotFound, int? FailedAt, string? FailureIssueCode);

/// <summary>Loads the guild's missing past seasons from Tacticus in one request (spec: guild-raid-season-history, "The
/// history loads in one request").</summary>
public sealed class LoadGuildRaidHistoryEndpoint : EndpointWithoutRequest<GuildRaidHistoryLoadResponse>
{
    public const string TacticusUnreachableIssueCode = "tacticusUnreachable";

    public override void Configure()
    {
        Post("guild/raid/seasons/load-history");
        Options(builder => builder.WithMetadata(UpstreamRateLimit.Fast));
        Summary(summary =>
        {
            summary.Summary = "Loads the guild's missing past Guild Raid seasons from Tacticus, as summaries.";
            summary.Description = "Reads the loadable seasons newest first, one Tacticus call each, until the guild "
                + "stores 12 seasons or none are left, and stores each as a summary (detail Summary). A season Tacticus "
                + "no longer serves is skipped; a failed read stops the loading and is reported in failedAt. A guild "
                + "with nothing to load answers at once without calling Tacticus.";
            summary.Response<GuildRaidHistoryLoadResponse>(StatusCodes.Status200OK, "What was loaded, skipped and where it stopped.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden, "guildRaidAccessDenied: None.");
            summary.Response(StatusCodes.Status404NotFound, "The profile is not provisioned.");
            summary.Response(StatusCodes.Status409Conflict,
                "guildNotLinked: no registered guild is linked to the caller; or guildRaidNotReady: there is a season "
                + "to load but the guild has no stored key.");
            summary.Response(StatusCodes.Status429TooManyRequests, UpstreamRateLimit.ResponseDescription);
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveCallerAsync(this, db, ProcessorState<CurrentUserState>().ProfileId, ct)
            is not { } linked)
        {
            return;
        }

        var (guild, caller) = linked;
        if (GuildRaidAccessPolicy.Effective(caller, guild) == GuildRaidAccess.None)
        {
            await this.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's raid access level does not allow this read.",
                GuildRaidReadAccess.AccessDeniedIssueCode);
            return;
        }

        var coordinator = Resolve<GuildRaidSeasonLoadCoordinator>();
        List<int> loaded = [];
        List<int> notFound = [];
        HashSet<int> tried = [];
        while (true)
        {
            // Read afresh each time: a load moves the floor, and another caller may store seasons meanwhile.
            var storedCount = await db.GuildRaidSeasons.CountAsync(season => season.GuildId == guild.Id, ct);
            var next = storedCount >= GuildRaidSeasonHistory.Kept
                ? null
                : (await GuildRaidSeasonHistory.LoadableAsync(db, guild, ct))
                    .Where(season => !tried.Contains(season))
                    .Select(season => (int?)season)
                    .FirstOrDefault();
            if (next is not { } season)
            {
                break;
            }

            if (string.IsNullOrEmpty(guild.GuildApiToken))
            {
                AddError("The guild has no stored Guild API key to read its seasons with.", "guildRaidNotReady");
                await Send.ErrorsAsync(StatusCodes.Status409Conflict, ct);
                return;
            }

            tried.Add(season);
            // Only the first 404 counts toward the floor: newest first, the same season counts on every history load,
            // so seasons Tacticus stopped serving set the floor after three loads instead of resetting each other.
            var failure = await coordinator.LoadAsync(
                    guild.Id, guild.GuildApiToken, season, ct, countMiss: notFound.Count == 0) switch
            {
                GuildRaidSeasonLoadResult.Stored => Track(loaded, season),
                GuildRaidSeasonLoadResult.NotFound => Track(notFound, season),
                GuildRaidSeasonLoadResult.KeyRejected => GuildRaidRefreshResult.TokenRejectedIssueCode,
                GuildRaidSeasonLoadResult.Unreadable => LoadGuildRaidSeasonEndpoint.TacticusUnavailableIssueCode,
                _ => TacticusUnreachableIssueCode,
            };
            if (failure is not null)
            {
                await Send.OkAsync(new GuildRaidHistoryLoadResponse(loaded, notFound, season, failure), ct);
                return;
            }
        }

        await Send.OkAsync(new GuildRaidHistoryLoadResponse(loaded, notFound, null, null), ct);
    }

    private static string? Track(List<int> seasons, int season)
    {
        seasons.Add(season);
        return null;
    }
}
