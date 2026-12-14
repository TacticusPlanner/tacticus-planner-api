using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The filter shared by the hits and summary reads, from the query string; every part is optional.</summary>
public class GuildRaidFilterRequest
{
    /// <summary>A stored season number, or <c>latest</c> for the newest season with a hit (else the newest stored
    /// season).</summary>
    public string Season { get; set; } = string.Empty;

    /// <summary>Boss × rarity pairs as <c>&lt;bossId&gt;:&lt;difficulty&gt;</c>, repeated or comma-separated; a pair
    /// covers the boss and its two primes. Default: the main bosses of the five highest sets with a hit in the
    /// season; none when the season has no hit.</summary>
    [QueryParam]
    public List<string>? Bosses { get; set; }

    /// <summary>Default <c>All</c>: the boss and its primes.</summary>
    [QueryParam]
    public GuildRaidEncounterFilter? Encounters { get; set; }

    /// <summary>Default <c>Battle</c>.</summary>
    [QueryParam]
    public GuildRaidDamageFilter? Damage { get; set; }

    /// <summary>Default <c>Exclude</c>: hits that left their encounter at 0 HP are left out.</summary>
    [QueryParam]
    public GuildRaidKillsFilter? Kills { get; set; }

    /// <summary>Guild player ids whose hits are left out before any figure is computed, repeated or comma-separated.
    /// WholeGuild only: any other level gets a 400 when the list is not empty.</summary>
    [QueryParam]
    public List<string>? ExcludedPlayers { get; set; }
}

public sealed class GuildRaidSummaryRequest : GuildRaidFilterRequest;

/// <summary>Turns a <see cref="GuildRaidFilterRequest"/> into the applied filter (spec: guild-raid-performance).</summary>
internal static class GuildRaidFilterQuery
{
    public const string MalformedSeasonMessage = "The season must be a stored season number or latest.";

    /// <summary>A season number, or null for <c>latest</c>; false for anything else.</summary>
    public static bool TryParseSeason(string? value, out int? seasonNumber)
    {
        seasonNumber = null;
        if (string.Equals(value, "latest", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            seasonNumber = number;
            return true;
        }

        return false;
    }

    /// <summary>The pairs sent, or null when none was; false when any value is malformed.</summary>
    public static bool TryParseBosses(List<string>? values, out List<GuildRaidBossPick>? picks)
    {
        picks = null;
        var parts = (values ?? [])
            .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();
        if (parts.Count == 0)
        {
            return true;
        }

        var parsed = new List<GuildRaidBossPick>();
        foreach (var part in parts)
        {
            if (!GuildRaidBossPick.TryParse(part, out var pick))
            {
                return false;
            }

            parsed.Add(pick);
        }

        picks = parsed;
        return true;
    }

    /// <summary>The most distinct players one read can exclude: a guild has at most 30 members, so this only bounds
    /// what a crafted request can make the read parse, echo and hash.</summary>
    public const int MaxExcludedPlayers = 100;

    /// <summary>The ids sent, distinct and sorted (empty when none was); false when any value is not a UUID, or when
    /// there are more than <see cref="MaxExcludedPlayers"/> distinct ids.</summary>
    public static bool TryParseExcludedPlayers(List<string>? values, out List<Guid> players)
    {
        players = [];
        foreach (var part in (values ?? [])
                     .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (!Guid.TryParse(part, out var player))
            {
                players = [];
                return false;
            }

            players.Add(player);
        }

        players = [.. players.Distinct().Order()];
        if (players.Count > MaxExcludedPlayers)
        {
            players = [];
            return false;
        }

        return true;
    }

    public const string MalformedExcludedPlayersMessage = "Each excluded player must be a guild player id (a UUID), at most 100 of them.";

    public const string ExcludedPlayersNotAllowedMessage = "Only a Whole guild caller can exclude players.";

    /// <summary>False when a caller below WholeGuild sent excluded players: watching a guild average move would
    /// reveal the excluded player's damage.</summary>
    public static bool AllowsExclusion(GuildRaidAccess access, IReadOnlyCollection<Guid> excluded) =>
        excluded.Count == 0 || access == GuildRaidAccess.WholeGuild;

    /// <summary>The season's catalog configuration, or null when the catalog lacks it.</summary>
    public static GameCatalogRaidBossSeasonView? CatalogSeason(IGameCatalogProvider catalog, GuildRaidSeason season) =>
        catalog.Current.RaidBossesView.Seasons.GetValueOrDefault(season.SeasonConfigId);

    /// <param name="automatic">The season's automatic pick (<see cref="GuildRaidBosses.Automatic(IReadOnlyList{GuildRaidAttack}, Func{GuildRaidAttack, string?})"/>),
    /// used when no pair was sent.</param>
    /// <param name="excludedPlayers">From <see cref="TryParseExcludedPlayers"/>.</param>
    public static GuildRaidSummaryFilter Resolve(
        GuildRaidFilterRequest req,
        List<GuildRaidBossPick>? picks,
        IReadOnlyList<Guid> excludedPlayers,
        IReadOnlyList<GuildRaidBossPick> automatic) =>
        new(
            picks is null ? automatic : GuildRaidBosses.Sorted(picks),
            picks is null,
            req.Encounters ?? GuildRaidEncounterFilter.All,
            req.Damage ?? GuildRaidDamageFilter.Battle,
            req.Kills ?? GuildRaidKillsFilter.Exclude,
            excludedPlayers);

    public const string UnknownFilterMessage = "Encounters, damage and kills take one of their listed values.";

    /// <summary>False when a filter names no value of its enum: query binding also takes any number.</summary>
    public static bool HasKnownValues(GuildRaidFilterRequest req) =>
        (req.Encounters is not { } encounters || Enum.IsDefined(encounters))
        && (req.Damage is not { } damage || Enum.IsDefined(damage))
        && (req.Kills is not { } kills || Enum.IsDefined(kills));

    public const string MalformedBossesMessage =
        "Each boss pick must be <bossId>:<difficulty>, with a difficulty from Common to Mythic.";
}

/// <param name="Seasons">Every season the guild stored, newest first.</param>
/// <param name="Filter">The applied filter, with the defaults resolved.</param>
/// <param name="AvailableBosses">Every boss × rarity pair with a hit in the season, whatever the filter.</param>
public sealed record GuildRaidSummaryResponse(
    int Season,
    IReadOnlyList<GuildRaidSeasonRef> Seasons,
    GuildRaidSummaryFilter Filter,
    IReadOnlyList<GuildRaidAvailableBoss> AvailableBosses,
    GuildRaidTotals? Totals,
    GuildRaidOverall? Overall,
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
            summary.Description = "Computed at read time from the stored hits, or for a summarised season (detail "
                + "Summary) from its summary rows, which keep each player's team and best hit per enemy, and its loops "
                + "as they were computed from the hits; the figures, comps, top hits and loops come out the same. The guild figures "
                + "and every PI use every hit in the filter; the caller's level only decides which sections and rows "
                + "come back. Own gets the guild's average per enemy but no other guild figure. A WholeGuild caller can exclude "
                + "players, whose hits then count in no filtered figure (totals and loops still count them). The guild's Raid "
                + "settings decide whether names show on others' top hits below Whole guild, and how many players must "
                + "have used a lineup before it is in comps or on others' top hits. Never calls the Tacticus API.";
            summary.Response<GuildRaidSummaryResponse>(StatusCodes.Status200OK, "The season's summary.");
            summary.Response(StatusCodes.Status400BadRequest, "A filter value is unknown, a boss pick or an excluded player is malformed, or a caller below WholeGuild excluded players.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden, "guildRaidAccessDenied: None.");
            summary.Response(StatusCodes.Status404NotFound,
                "The profile is not provisioned, or guildRaidSeasonNotFound: the guild stored no such season.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(GuildRaidSummaryRequest req, CancellationToken ct)
    {
        if (!GuildRaidFilterQuery.TryParseSeason(req.Season, out var seasonNumber))
        {
            AddError(request => request.Season, GuildRaidFilterQuery.MalformedSeasonMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (!GuildRaidFilterQuery.TryParseBosses(req.Bosses, out var picks))
        {
            AddError(request => request.Bosses!, GuildRaidFilterQuery.MalformedBossesMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (!GuildRaidFilterQuery.HasKnownValues(req))
        {
            AddError(GuildRaidFilterQuery.UnknownFilterMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (!GuildRaidFilterQuery.TryParseExcludedPlayers(req.ExcludedPlayers, out var excludedPlayers))
        {
            AddError(request => request.ExcludedPlayers!, GuildRaidFilterQuery.MalformedExcludedPlayersMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveAsync(
                this, db, ProcessorState<CurrentUserState>().ProfileId, seasonNumber,
                access => access != GuildRaidAccess.None, ct) is not { } context)
        {
            return;
        }

        if (!GuildRaidFilterQuery.AllowsExclusion(context.Access, excludedPlayers))
        {
            AddError(request => request.ExcludedPlayers!, GuildRaidFilterQuery.ExcludedPlayersNotAllowedMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var settings = context.Guild.RaidSettings ?? GuildRaidSettings.Default;
        var privacy = new GuildRaidPrivacy(settings.TeamMinimumPlayers, settings.ShowNames);
        var (filter, available, sections) = context.Season.Detail == GuildRaidSeasonDetail.Summary
            ? await FromSummaryAsync(req, picks, excludedPlayers, db, context, privacy, ct)
            : await FromHitsAsync(req, picks, excludedPlayers, db, context, privacy, ct);
        var calendar = GuildRaidSeasonCalendar.From(Resolve<IGameCatalogProvider>());
        var seasons = await GuildRaidSeasonHistory.ListAsync(db, context.Guild, calendar, ct);

        await Send.OkAsync(new GuildRaidSummaryResponse(
            context.Season.SeasonNumber, seasons, filter, available,
            sections.Totals, sections.Overall, sections.Enemies, sections.Loops, sections.Comps, sections.Players), ct);
    }

    private async Task<(GuildRaidSummaryFilter, IReadOnlyList<GuildRaidAvailableBoss>, GuildRaidSummarySections)> FromHitsAsync(
        GuildRaidSummaryRequest req, List<GuildRaidBossPick>? picks, List<Guid> excludedPlayers, PlannerDbContext db,
        GuildRaidReadAccess.Context context, GuildRaidPrivacy privacy, CancellationToken ct)
    {
        var attacks = await db.GuildRaidAttacks.AsNoTracking()
            .Where(attack => attack.GuildRaidSeasonId == context.Season.Id)
            .ToListAsync(ct);
        if (attacks.Count == 0)
        {
            // A refresh may have summarised the season since its detail was read: its hits are gone, its rows are
            // stored. Summarising never goes back, so reading the detail again settles it.
            var current = await db.GuildRaidSeasons.AsNoTracking().SingleAsync(season => season.Id == context.Season.Id, ct);
            if (current.Detail == GuildRaidSeasonDetail.Summary)
            {
                return await FromSummaryAsync(req, picks, excludedPlayers, db, context with { Season = current }, privacy, ct);
            }
        }

        var players = await GuildRaidReadAccess.PlayersAsync(
            db, Resolve<GuildPlayerRegistry>(), context,
            [.. attacks.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)).Distinct()], ct);
        var catalogSeason = GuildRaidFilterQuery.CatalogSeason(Resolve<IGameCatalogProvider>(), context.Season);
        var bossOf = GuildRaidBosses.BossOf(attacks, catalogSeason);
        var filter = GuildRaidFilterQuery.Resolve(req, picks, excludedPlayers, GuildRaidBosses.Automatic(attacks, bossOf));
        var sections = GuildRaidSummaryCalculator.Compute(
            attacks, attack => players[GuildClaimEvaluator.Key(attack.TacticusUserIdHash)], context.Access, filter, bossOf,
            privacy);
        return (filter, GuildRaidBosses.Available(attacks, bossOf), sections);
    }

    /// <summary>A summarised season's figures from its rows (spec: guild-raid-performance, "A summarised season reads its
    /// figures from the summary").</summary>
    private async Task<(GuildRaidSummaryFilter, IReadOnlyList<GuildRaidAvailableBoss>, GuildRaidSummarySections)> FromSummaryAsync(
        GuildRaidSummaryRequest req, List<GuildRaidBossPick>? picks, List<Guid> excludedPlayers, PlannerDbContext db,
        GuildRaidReadAccess.Context context, GuildRaidPrivacy privacy, CancellationToken ct)
    {
        var rows = await db.GuildRaidSeasonSummaryRows.AsNoTracking()
            .Where(row => row.GuildRaidSeasonId == context.Season.Id)
            .ToListAsync(ct);
        var players = await GuildRaidReadAccess.PlayersAsync(
            db, Resolve<GuildPlayerRegistry>(), context,
            [.. rows.Select(row => (row.TacticusUserIdHash, row.TacticusUserIdSuffix)).Distinct()], ct);
        var filter = GuildRaidFilterQuery.Resolve(req, picks, excludedPlayers, GuildRaidBosses.Automatic(rows));
        var sections = GuildRaidSummaryCalculator.Compute(
            rows, row => players[GuildClaimEvaluator.Key(row.TacticusUserIdHash)], context.Access, filter,
            context.Season.SummaryLoops, privacy);
        return (filter, GuildRaidBosses.Available(rows), sections);
    }
}
