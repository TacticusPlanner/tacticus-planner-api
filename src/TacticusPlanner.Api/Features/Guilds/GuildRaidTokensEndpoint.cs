using System.Data;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>Whether a Guild Raid page is hidden from the caller's role. A read only hidden pages use answers 403 with
/// <see cref="HiddenIssueCode"/>; reads every page shares stay open.</summary>
internal static class GuildRaidPageAccess
{
    public const string HiddenIssueCode = "guildRaidPageHidden";

    public static bool IsHidden(GuildRaidSettings settings, GuildRole role, GuildRaidPage page) =>
        settings.HiddenPagesOf(role).Contains(page);
}

public sealed class GetGuildRaidTokensEndpoint : EndpointWithoutRequest<GuildRaidTokensResponse>
{
    public override void Configure()
    {
        Get("guild/raid/tokens");
        Summary(summary =>
        {
            summary.Summary = "Counts each player's raid tokens (battle hits) and bombs in the guild's newest 12 stored "
                + "seasons, as far as the caller's raid access allows.";
            summary.Description = "Seasons go oldest first. A null cell means no hit is recorded; a current member reads 0 "
                + "in the live season. Averages cover final seasons only. The guild row is computed over every player. "
                + "Reads only stored data and never calls the Tacticus API.";
            summary.Response<GuildRaidTokensResponse>(StatusCodes.Status200OK, "The Tokens table.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden,
                "guildRaidAccessDenied: None; or guildRaidPageHidden: the guild hides Tokens from the caller's role.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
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
        var settings = guild.RaidSettings ?? GuildRaidSettings.Default;
        var access = GuildRaidAccessPolicy.Effective(caller, settings);
        if (access == GuildRaidAccess.None)
        {
            await this.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's raid access level does not allow this read.",
                GuildRaidReadAccess.AccessDeniedIssueCode);
            return;
        }

        if (GuildRaidPageAccess.IsHidden(settings, caller.Role, GuildRaidPage.Tokens))
        {
            await this.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's leaders hide Tokens from your role.",
                GuildRaidPageAccess.HiddenIssueCode);
            return;
        }

        var seasons = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.GuildId == guild.Id)
            .OrderByDescending(season => season.SeasonNumber)
            .Take(GuildRaidTokensCalculator.MaxSeasons)
            .Select(season => new { season.Id, season.SeasonNumber, Final = season.FinalizedAt != null })
            .ToListAsync(ct);
        var seasonIds = seasons.Select(season => season.Id).ToList();
        var numberOf = seasons.ToDictionary(season => season.Id, season => season.SeasonNumber);

        // Counts per season, player and damage type, grouped in the database: no hit row is loaded. A full season counts
        // its hits, a summarised one its summary rows (spec: guild-raid-tokens); a season is only ever one of the two,
        // and both are read in one repeatable-read snapshot, so a season summarised meanwhile is counted once.
        var groups = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var fromHits = await db.GuildRaidAttacks.AsNoTracking()
                .Where(attack => seasonIds.Contains(attack.GuildRaidSeasonId))
                .GroupBy(attack => new { attack.GuildRaidSeasonId, attack.TacticusUserIdHash, attack.DamageType })
                .Select(group => new TokensGroup(
                    group.Key.GuildRaidSeasonId,
                    group.Key.TacticusUserIdHash,
                    group.Key.DamageType,
                    group.Max(attack => attack.TacticusUserIdSuffix),
                    group.Count()))
                .ToListAsync(ct);
            var fromSummaries = await db.GuildRaidSeasonSummaryRows.AsNoTracking()
                .Where(row => seasonIds.Contains(row.GuildRaidSeasonId))
                .GroupBy(row => new { row.GuildRaidSeasonId, row.TacticusUserIdHash, row.DamageType })
                .Select(group => new TokensGroup(
                    group.Key.GuildRaidSeasonId,
                    group.Key.TacticusUserIdHash,
                    group.Key.DamageType,
                    group.Max(row => row.TacticusUserIdSuffix),
                    group.Sum(row => row.Hits)))
                .ToListAsync(ct);
            await transaction.CommitAsync(ct);
            return fromHits.Concat(fromSummaries).ToList();
        });

        // The roster members too: a member without a hit still gets a row and the live season's 0, even when the
        // roster save that should have recorded them as a player failed.
        var seen = groups.Select(group => (Hash: group.TacticusUserIdHash, group.Suffix))
            .Concat(guild.Members
                .Where(member => member.TacticusUserIdHash is not null)
                .Select(member => (Hash: member.TacticusUserIdHash!.Value, Suffix: (string?)GuildRaidEntryNormalizer.UserIdSuffixOf(member.TacticusUserId.Value))))
            .DistinctBy(entry => GuildClaimEvaluator.Key(entry.Hash))
            .ToList();
        var players = await GuildRaidReadAccess.PlayersAsync(db, Resolve<GuildPlayerRegistry>(), guild, caller, seen, ct);
        var counts = groups
            .Select(group => new GuildRaidTokensCount(
                numberOf[group.GuildRaidSeasonId],
                GuildClaimEvaluator.Key(group.TacticusUserIdHash),
                group.DamageType == GuildRaidDamageType.Battle ? group.Count : 0,
                group.DamageType == GuildRaidDamageType.Bomb ? group.Count : 0))
            .ToList();
        var roster = guild.Members
            .Where(member => member.TacticusUserIdHash is not null)
            .Select(member => GuildClaimEvaluator.Key(member.TacticusUserIdHash!.Value))
            .ToHashSet(StringComparer.Ordinal);

        var full = GuildRaidTokensCalculator.Compute(
            [.. seasons.OrderBy(season => season.SeasonNumber).Select(season => new GuildRaidTokensSeasonInput(season.SeasonNumber, season.Final))],
            GuildRaidSeasonCalendar.From(Resolve<IGameCatalogProvider>()),
            settings.Tokens,
            counts,
            roster,
            players);
        await Send.OkAsync(GuildRaidTokensCalculator.Shape(full, access), ct);
    }

    private sealed record TokensGroup(
        GuildRaidSeasonId GuildRaidSeasonId,
        TacticusUserIdHash TacticusUserIdHash,
        GuildRaidDamageType DamageType,
        string? Suffix,
        int Count);
}
