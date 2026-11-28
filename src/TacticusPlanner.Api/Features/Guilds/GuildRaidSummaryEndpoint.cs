using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The summary's filter, from the query string; every part is optional and defaults to V1's live rule.</summary>
public sealed class GuildRaidSummaryRequest
{
    public int Season { get; set; }

    /// <summary>Rarities to include; default the two highest with a main-boss hit in the season.</summary>
    [QueryParam]
    public List<GuildRaidDifficulty>? Difficulties { get; set; }

    /// <summary>Default <c>Boss</c>.</summary>
    [QueryParam]
    public GuildRaidEncounterFilter? Encounters { get; set; }

    /// <summary>Default <c>Battle</c>.</summary>
    [QueryParam]
    public GuildRaidDamageFilter? Damage { get; set; }

    /// <summary>Default <c>Exclude</c>: hits that left their encounter at 0 HP are left out.</summary>
    [QueryParam]
    public GuildRaidKillsFilter? Kills { get; set; }
}

/// <param name="Seasons">Every season the guild stored, newest first.</param>
/// <param name="Filter">The applied filter, with the defaults resolved.</param>
public sealed record GuildRaidSummaryResponse(
    int Season,
    IReadOnlyList<GuildRaidSeasonRef> Seasons,
    GuildRaidSummaryFilter Filter,
    GuildRaidTotals? Totals,
    IReadOnlyList<GuildRaidEnemySummary>? Enemies,
    IReadOnlyList<GuildRaidLoopSummary>? Loops,
    IReadOnlyList<GuildRaidCompSummary>? Comps,
    IReadOnlyList<GuildRaidPlayerFigures>? Players);

public sealed class GetGuildRaidSummaryEndpoint : Endpoint<GuildRaidSummaryRequest, GuildRaidSummaryResponse>
{
    public override void Configure()
    {
        Get("guild/raid/seasons/{season}/summary");
        Summary(summary =>
        {
            summary.Summary = "Summarizes a stored raid season over a filter, as far as the caller's raid access allows.";
            summary.Description = "Computed from stored hits at read time; nothing derived is stored. The guild figures "
                + "and every PI use every hit in the filter; the caller's level only decides which sections and rows "
                + "come back. A lineup fewer than three players used is never in comps. Never calls the Tacticus API.";
            summary.Response<GuildRaidSummaryResponse>(StatusCodes.Status200OK, "The season's summary.");
            summary.Response(StatusCodes.Status400BadRequest, "A filter value is unknown.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden, "guildRaidAccessDenied: None.");
            summary.Response(StatusCodes.Status404NotFound,
                "The profile is not provisioned, or guildRaidSeasonNotFound: the guild stored no such season.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(GuildRaidSummaryRequest req, CancellationToken ct)
    {
        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveAsync(
                this, db, ProcessorState<CurrentUserState>().ProfileId, req.Season,
                access => access != GuildRaidAccess.None, ct) is not { } context)
        {
            return;
        }

        var attacks = await db.GuildRaidAttacks.AsNoTracking()
            .Where(attack => attack.GuildRaidSeasonId == context.Season.Id)
            .ToListAsync(ct);
        var players = await GuildRaidReadAccess.PlayersAsync(
            db, Resolve<GuildPlayerRegistry>(), context,
            [.. attacks.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)).Distinct()], ct);
        var filter = new GuildRaidSummaryFilter(
            req.Difficulties is { Count: > 0 } chosen
                ? [.. chosen.Distinct().Order()]
                : GuildRaidSummaryCalculator.DefaultDifficulties(attacks),
            req.Encounters ?? GuildRaidEncounterFilter.Boss,
            req.Damage ?? GuildRaidDamageFilter.Battle,
            req.Kills ?? GuildRaidKillsFilter.Exclude);
        var sections = GuildRaidSummaryCalculator.Compute(
            attacks, attack => players[GuildClaimEvaluator.Key(attack.TacticusUserIdHash)], context.Access, filter);
        var seasons = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.GuildId == context.Guild.Id)
            .OrderByDescending(season => season.SeasonNumber)
            .Select(season => new GuildRaidSeasonRef(season.SeasonNumber, season.FinalizedAt != null))
            .ToListAsync(ct);

        await Send.OkAsync(new GuildRaidSummaryResponse(
            context.Season.SeasonNumber, seasons, filter,
            sections.Totals, sections.Enemies, sections.Loops, sections.Comps, sections.Players), ct);
    }
}
