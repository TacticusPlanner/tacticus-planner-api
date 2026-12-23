using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The summary's filter without a season or excluded players; every part is optional.</summary>
public sealed class GuildRaidHistoryRequest : IGuildRaidHitFilter
{
    /// <summary>Boss × rarity pairs as <c>&lt;bossId&gt;:&lt;difficulty&gt;</c>, repeated or comma-separated, applied
    /// to every season. Default: each season's own automatic pick, as its summary uses.</summary>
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
}

public sealed class GetGuildRaidHistoryEndpoint : Endpoint<GuildRaidHistoryRequest, GuildRaidHistoryResponse>
{
    public override void Configure()
    {
        Get("guild/raid/history");
        Summary(summary =>
        {
            summary.Summary = "Compares each player's performance index across the guild's newest 12 stored seasons for "
                + "one filter, as far as the caller's raid access allows.";
            summary.Description = "Seasons go oldest first, each with the guild's median. A PI equals the one that season's "
                + "summary returns for the same filter; a season without a hit in it is null, never 0. Every figure is "
                + "computed over the whole guild. Reads only stored data and never calls the Tacticus API.";
            summary.Response<GuildRaidHistoryResponse>(StatusCodes.Status200OK, "The History figures.");
            summary.Response(StatusCodes.Status400BadRequest, "A filter value is unknown, or a boss pick is malformed.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden,
                "guildRaidAccessDenied: None; or guildRaidPageHidden: the guild hides History from the caller's role.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(GuildRaidHistoryRequest req, CancellationToken ct)
    {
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

        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveCallerAsync(this, db, ProcessorState<CurrentUserState>().ProfileId, ct)
            is not { } linked)
        {
            return;
        }

        var (guild, caller) = linked;
        var settings = guild.RaidSettings ?? GuildRaidSettings.Default;
        var access = GuildRaidAccessPolicy.Effective(caller, settings);
        if (access == GuildRaidAccess.None)
        {
            await this.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's raid access level does not allow this read.",
                GuildRaidReadAccess.AccessDeniedIssueCode);
            return;
        }

        if (GuildRaidPageAccess.IsHidden(settings, caller.Role, GuildRaidPage.History))
        {
            await this.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's leaders hide History from your role.",
                GuildRaidPageAccess.HiddenIssueCode);
            return;
        }

        var seasons = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.GuildId == guild.Id)
            .OrderByDescending(season => season.SeasonNumber)
            .Take(GuildRaidHistoryCalculator.MaxSeasons)
            .Select(season => new { season.Id, season.SeasonNumber, season.SeasonConfigId, Final = season.FinalizedAt != null })
            .ToListAsync(ct);
        var seasonIds = seasons.Select(season => season.Id).ToList();

        // Grouped in the database down to what the filter tells apart: no hit row, and none of their units, is loaded.
        var groups = await db.GuildRaidAttacks.AsNoTracking()
            .Where(attack => seasonIds.Contains(attack.GuildRaidSeasonId))
            .GroupBy(attack => new
            {
                attack.GuildRaidSeasonId,
                attack.TacticusUserIdHash,
                attack.Difficulty,
                attack.Set,
                attack.EncounterIndex,
                attack.EncounterType,
                attack.UnitSetId,
                attack.DamageType,
                IsKill = attack.RemainingHp == 0,
            })
            .Select(group => new
            {
                group.Key,
                Suffix = group.Max(attack => attack.TacticusUserIdSuffix),
                Hits = group.Count(),
                Damage = group.Sum(attack => (long)attack.DamageDealt),
            })
            .ToListAsync(ct);
        var players = await GuildRaidReadAccess.PlayersAsync(
            db, Resolve<GuildPlayerRegistry>(), guild, caller,
            [.. groups.Select(group => (group.Key.TacticusUserIdHash, group.Suffix))
                .DistinctBy(entry => GuildClaimEvaluator.Key(entry.TacticusUserIdHash))],
            ct);

        var hitsOf = groups.ToLookup(
            group => group.Key.GuildRaidSeasonId,
            group => new GuildRaidHistoryHits(
                GuildClaimEvaluator.Key(group.Key.TacticusUserIdHash),
                group.Key.Difficulty,
                group.Key.Set,
                group.Key.EncounterIndex,
                group.Key.EncounterType,
                group.Key.UnitSetId,
                group.Key.DamageType,
                group.Key.IsKill,
                group.Hits,
                group.Damage));
        var catalog = Resolve<IGameCatalogProvider>();
        var configurations = catalog.Current.RaidBossesView.Seasons;
        var full = GuildRaidHistoryCalculator.Compute(
            [.. seasons.OrderBy(season => season.SeasonNumber).Select(season => new GuildRaidHistorySeasonInput(
                season.SeasonNumber,
                season.Final,
                configurations.GetValueOrDefault(season.SeasonConfigId),
                [.. hitsOf[season.Id]]))],
            GuildRaidSeasonCalendar.From(catalog),
            GuildRaidFilterQuery.Resolve(req, picks, [], () => []),
            players);
        await Send.OkAsync(GuildRaidHistoryCalculator.Shape(full, access), ct);
    }
}
