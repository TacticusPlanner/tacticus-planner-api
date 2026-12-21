using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

public sealed class LoadGuildRaidSeasonRequest
{
    public int Season { get; set; }
}

/// <summary>Loads a past season the guild never stored from Tacticus, as a summary (spec: guild-raid-season-history).</summary>
public sealed class LoadGuildRaidSeasonEndpoint : Endpoint<LoadGuildRaidSeasonRequest, GuildRaidSeasonRef>
{
    public const string TacticusUnavailableIssueCode = "tacticusUnavailable";

    public override void Configure()
    {
        Post("guild/raid/seasons/{season}/load");
        Options(builder => builder.WithMetadata(UpstreamRateLimit.Fast));
        Summary(summary =>
        {
            summary.Summary = "Loads a past Guild Raid season from Tacticus and stores its summary.";
            summary.Description = "For a season listed NotLoaded in the summary's seasons. Reads it with the guild's "
                + "stored key and stores only its summary (detail Summary), never its hits. A stored season answers "
                + "from the store without calling Tacticus; concurrent loads of one season share one upstream read.";
            summary.Response<GuildRaidSeasonRef>(StatusCodes.Status200OK, "The season, as stored.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden, "guildRaidAccessDenied: None.");
            summary.Response(StatusCodes.Status404NotFound,
                "The profile is not provisioned, or guildRaidSeasonNotFound: the season is not loadable, or Tacticus "
                + "no longer serves it.");
            summary.Response(StatusCodes.Status409Conflict,
                "guildNotLinked: no registered guild is linked to the caller; or guildRaidNotReady: the guild has no "
                + "stored key.");
            summary.Response(StatusCodes.Status429TooManyRequests, UpstreamRateLimit.ResponseDescription);
            summary.Response(StatusCodes.Status502BadGateway,
                "tacticusUnavailable: Tacticus answered for another season or unreadably; or guildRaidTokenRejected: "
                + "it refused the stored key.");
            summary.Response(StatusCodes.Status503ServiceUnavailable, "Tacticus could not be reached.");
        });
    }

    public override async Task HandleAsync(LoadGuildRaidSeasonRequest req, CancellationToken ct)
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

        var calendar = GuildRaidSeasonCalendar.From(Resolve<IGameCatalogProvider>());
        var stored = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.GuildId == guild.Id && season.SeasonNumber == req.Season)
            .Select(season => new { Final = season.FinalizedAt != null, season.Detail })
            .SingleOrDefaultAsync(ct);
        if (stored is not null)
        {
            await Send.OkAsync(GuildRaidSeasonRef.Of(req.Season, stored.Final, stored.Detail, calendar), ct);
            return;
        }

        if (!(await GuildRaidSeasonHistory.LoadableAsync(db, guild, ct)).Contains(req.Season))
        {
            await SeasonNotFoundAsync(ct);
            return;
        }

        if (string.IsNullOrEmpty(guild.GuildApiToken))
        {
            AddError("The guild has no stored Guild API key to read the season with.", "guildRaidNotReady");
            await Send.ErrorsAsync(StatusCodes.Status409Conflict, ct);
            return;
        }

        switch (await Resolve<GuildRaidSeasonLoadCoordinator>().LoadAsync(guild.Id, guild.GuildApiToken, req.Season, ct))
        {
            case GuildRaidSeasonLoadResult.Stored loaded:
                await Send.OkAsync(GuildRaidSeasonRef.Of(loaded.Season, loaded.Final, loaded.Detail, calendar), ct);
                break;
            case GuildRaidSeasonLoadResult.NotFound:
                await SeasonNotFoundAsync(ct);
                break;
            case GuildRaidSeasonLoadResult.KeyRejected:
                AddError("The Tacticus API rejected the stored Guild API token.", GuildRaidRefreshResult.TokenRejectedIssueCode);
                await Send.ErrorsAsync(StatusCodes.Status502BadGateway, ct);
                break;
            case GuildRaidSeasonLoadResult.Unreadable:
                AddError("The Tacticus API answered with a season that could not be read.", TacticusUnavailableIssueCode);
                await Send.ErrorsAsync(StatusCodes.Status502BadGateway, ct);
                break;
            default:
                AddError("The Tacticus Guild Raid API is currently unavailable.");
                await Send.ErrorsAsync(StatusCodes.Status503ServiceUnavailable, ct);
                break;
        }
    }

    private Task SeasonNotFoundAsync(CancellationToken ct) =>
        this.SendProblemAsync(
            StatusCodes.Status404NotFound, ct, "Tacticus does not serve this season for the guild.",
            GuildRaidReadAccess.SeasonNotFoundIssueCode);
}
