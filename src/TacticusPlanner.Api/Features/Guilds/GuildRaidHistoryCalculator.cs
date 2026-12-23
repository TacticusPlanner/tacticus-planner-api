using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Features.Guilds;

/// <param name="StartsAt">From the catalog's season calendar; null when it cannot place seasons.</param>
/// <param name="EndsAt">The end of the play days; null with <paramref name="StartsAt"/>.</param>
/// <param name="Matched">Whether any hit of the season is in the filter.</param>
/// <param name="Median">The median PI of every player with one; null when no player has one.</param>
/// <param name="RankedPlayers">How many players have a PI; null below Whole guild.</param>
public sealed record GuildRaidHistorySeason(
    int Season,
    bool Final,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt,
    bool Matched,
    double? Median,
    int? RankedPlayers);

/// <summary>A player's figures in one season; all null without a hit in the filter, so a missed season is never 0.</summary>
/// <param name="Rank">1 plus the players with a higher PI; null without a PI and below Whole guild.</param>
public sealed record GuildRaidHistoryCell(double? Pi, int? Hits, int? Rank)
{
    public static readonly GuildRaidHistoryCell None = new(null, null, null);
}

/// <param name="Cells">One per season of the response, in its order.</param>
public sealed record GuildRaidHistoryRow(GuildRaidPlayerRef Player, IReadOnlyList<GuildRaidHistoryCell> Cells);

/// <param name="Seasons">The newest stored seasons, oldest first.</param>
/// <param name="Players">The rows the caller's level allows, by label.</param>
public sealed record GuildRaidHistoryResponse(
    IReadOnlyList<GuildRaidHistorySeason> Seasons, IReadOnlyList<GuildRaidHistoryRow> Players);

/// <summary>One player's hits of one kind on one encounter of a season, accumulated.</summary>
/// <param name="PlayerKey"><see cref="GuildClaimEvaluator.Key"/> of the player's hash.</param>
/// <param name="IsKill">Whether the hits left the encounter at 0 HP.</param>
public sealed record GuildRaidHistoryHits(
    string PlayerKey,
    GuildRaidDifficulty Difficulty,
    int Set,
    int EncounterIndex,
    GuildRaidEncounterType EncounterType,
    string UnitSetId,
    GuildRaidDamageType DamageType,
    bool IsKill,
    int Hits,
    long Damage);

/// <summary>One stored season to read, with every hit it stored.</summary>
/// <param name="CatalogSeason">The season's catalog configuration, or null when the catalog lacks it.</param>
public sealed record GuildRaidHistorySeasonInput(
    int Season, bool Final, GameCatalogRaidBossSeasonView? CatalogSeason, IReadOnlyList<GuildRaidHistoryHits> Hits);

/// <summary>
/// Builds the History read (spec: guild-raid-history). Pure: every PI, median and rank is computed over the whole
/// guild, and <see cref="Shape"/> only cuts the output to the caller's level.
/// </summary>
public static class GuildRaidHistoryCalculator
{
    /// <summary>The most seasons the read covers, newest first before they are put oldest first.</summary>
    public const int MaxSeasons = 12;

    /// <param name="seasons">The seasons to cover, oldest first.</param>
    /// <param name="filter">When <see cref="GuildRaidSummaryFilter.Automatic"/>, each season uses its own automatic
    /// pick, as its summary does; otherwise the same pairs apply to every season.</param>
    /// <param name="players">Every guild player, keyed like the hits.</param>
    public static GuildRaidHistoryResponse Compute(
        IReadOnlyList<GuildRaidHistorySeasonInput> seasons,
        GuildRaidSeasonCalendar? calendar,
        GuildRaidSummaryFilter filter,
        IReadOnlyDictionary<string, GuildRaidPlayerRef> players)
    {
        var columns = new List<GuildRaidHistorySeason>();
        var cellsByPlayer = new Dictionary<string, GuildRaidHistoryCell[]>(StringComparer.Ordinal);
        foreach (var (season, position) in seasons.Select((season, position) => (season, position)))
        {
            var cells = SeasonCells(season, filter);
            var indexes = cells.Values.Select(cell => cell.Pi).OfType<double>().Order().ToList();
            columns.Add(new GuildRaidHistorySeason(
                season.Season,
                season.Final,
                calendar?.StartsAt(season.Season),
                calendar?.EndsAt(season.Season),
                cells.Count > 0,
                Median(indexes),
                indexes.Count));
            foreach (var (key, cell) in cells)
            {
                if (!cellsByPlayer.TryGetValue(key, out var row))
                {
                    row = [.. Enumerable.Repeat(GuildRaidHistoryCell.None, seasons.Count)];
                    cellsByPlayer[key] = row;
                }

                row[position] = cell with
                {
                    Rank = cell.Pi is { } pi ? 1 + indexes.Count(other => other > pi) : null,
                };
            }
        }

        var rows = cellsByPlayer
            .Where(entry => entry.Value.Any(cell => cell.Pi is not null))
            .Select(entry => new GuildRaidHistoryRow(players[entry.Key], entry.Value))
            .OrderBy(row => row.Player.Label is null)
            .ThenBy(row => row.Player.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Player.PlayerId)
            .ToList();
        return new GuildRaidHistoryResponse(columns, rows);
    }

    /// <summary>The figures <paramref name="access"/> may read: every row with ranks at Whole guild, the caller's own
    /// row at Own and Own-and-aggregates, no row at Guild aggregates. The median is kept at every level that reads.</summary>
    public static GuildRaidHistoryResponse Shape(GuildRaidHistoryResponse full, GuildRaidAccess access) =>
        access == GuildRaidAccess.WholeGuild
            ? full
            : new GuildRaidHistoryResponse(
                [.. full.Seasons.Select(season => season with { RankedPlayers = null })],
                GuildRaidAccessPolicy.ReadsOwn(access)
                    ? [.. full.Players.Where(row => row.Player.IsCaller)
                        .Select(row => row with { Cells = [.. row.Cells.Select(cell => cell with { Rank = null })] })]
                    : []);

    /// <summary>The unranked cell of every player with a hit in the filter.</summary>
    private static Dictionary<string, GuildRaidHistoryCell> SeasonCells(
        GuildRaidHistorySeasonInput season, GuildRaidSummaryFilter filter)
    {
        var bossOf = GuildRaidBosses.BossOfEncounter(season.Hits.Select(Encounter), season.CatalogSeason);
        var picks = (filter.Automatic
                ? GuildRaidBosses.Automatic(season.Hits.Select(hits => (hits.Difficulty, hits.Set, bossOf(Encounter(hits)))))
                : filter.Bosses)
            .ToHashSet();
        var filtered = season.Hits
            .Where(hits => bossOf(Encounter(hits)) is { } boss
                && picks.Contains(new GuildRaidBossPick(boss, hits.Difficulty))
                && GuildRaidSummaryCalculator.Matches(hits.EncounterType, hits.DamageType, hits.IsKill, filter))
            .ToList();
        var averages = GuildRaidPerformanceIndex.Averages(filtered.Select(Damage));
        return filtered.GroupBy(hits => hits.PlayerKey, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => new GuildRaidHistoryCell(
                    GuildRaidPerformanceIndex.Of(group.Select(Damage), averages), group.Sum(hits => hits.Hits), null),
                StringComparer.Ordinal);
    }

    private static GuildRaidEncounter Encounter(GuildRaidHistoryHits hits) =>
        new(hits.Difficulty, hits.Set, hits.EncounterType, hits.UnitSetId);

    private static GuildRaidEnemyDamage Damage(GuildRaidHistoryHits hits) =>
        new(new GuildRaidEnemyPosition(hits.Difficulty, hits.Set, hits.EncounterIndex), hits.Hits, hits.Damage);

    private static double? Median(List<double> sorted) =>
        sorted.Count == 0 ? null
        : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2]
        : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
}
