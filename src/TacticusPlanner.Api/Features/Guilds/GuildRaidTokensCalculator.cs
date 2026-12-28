using TacticusPlanner.Domain.GuildRaids;

namespace TacticusPlanner.Api.Features.Guilds;

/// <param name="StartsAt">From the catalog's season calendar; null when it cannot place seasons.</param>
/// <param name="EndsAt">The end of the play days; null with <paramref name="StartsAt"/>.</param>
/// <param name="TokenDays">The days of tokens the season gets (its play days and the break day before it); null when the
/// catalog cannot place seasons.</param>
/// <param name="TokensPerSeason">The guild's current tokens setting applied to this season.</param>
public sealed record GuildRaidTokensSeason(
    int Season, bool Final, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, int? TokenDays, int TokensPerSeason);

/// <summary>A player's battle hits (one token each, a killing blow included) and bomb hits in one season; both null
/// when no hit is recorded (they were not in the guild, or did not attack).</summary>
public sealed record GuildRaidTokensCell(int? Tokens, int? Bombs)
{
    public static readonly GuildRaidTokensCell None = new(null, null);
}

/// <param name="Cells">One per season of the response, in its order; empty (<see cref="GuildRaidTokensCell.None"/>)
/// where the player has no hit recorded, except that a current member reads 0 in the live season.</param>
/// <param name="AverageTokens">The mean of the non-null cells over final seasons; null when there are none.</param>
public sealed record GuildRaidTokensRow(
    GuildRaidPlayerRef Player, IReadOnlyList<GuildRaidTokensCell> Cells, double? AverageTokens, double? AverageBombs);

/// <summary>The mean tokens and bombs over every player's recorded cell in one season; both null when no player has
/// one.</summary>
public sealed record GuildRaidTokensAverage(double? Tokens, double? Bombs)
{
    public static readonly GuildRaidTokensAverage None = new(null, null);
}

/// <param name="Cells">One per season; empty (<see cref="GuildRaidTokensAverage.None"/>) when no player has a recorded
/// cell there.</param>
/// <param name="AverageTokens">The mean of the non-null cells over final seasons; null when there are none.</param>
public sealed record GuildRaidTokensGuild(
    IReadOnlyList<GuildRaidTokensAverage> Cells, double? AverageTokens, double? AverageBombs);

/// <param name="Seasons">The newest stored seasons, oldest first.</param>
/// <param name="Players">The rows the caller's level allows, by label.</param>
/// <param name="Guild">Computed over every player, whatever the caller's level.</param>
public sealed record GuildRaidTokensResponse(
    IReadOnlyList<GuildRaidTokensSeason> Seasons, IReadOnlyList<GuildRaidTokensRow> Players, GuildRaidTokensGuild Guild);

/// <summary>One stored season to count, as read from the guild's seasons.</summary>
public sealed record GuildRaidTokensSeasonInput(int Season, bool Final);

/// <summary>A player's hits of one damage type in one season: <paramref name="PlayerKey"/> is
/// <see cref="Domain.Guilds.GuildClaimEvaluator.Key"/> of their hash.</summary>
public sealed record GuildRaidTokensCount(int Season, string PlayerKey, int Battle, int Bombs);

/// <summary>
/// Builds the Tokens table from per-player, per-season hit counts (spec: guild-raid-tokens). Pure: the endpoint loads
/// the counts and shapes the result to the caller's level, so a figure never depends on the level.
/// </summary>
public static class GuildRaidTokensCalculator
{
    /// <summary>The most seasons the read covers, newest first before they are put oldest first.</summary>
    public const int MaxSeasons = 12;

    /// <param name="seasons">The seasons to cover, oldest first.</param>
    /// <param name="rosterKeys">The keys of the guild's current roster members.</param>
    /// <param name="players">Every guild player, keyed like <paramref name="counts"/>.</param>
    /// <returns>Every row and the guild row.</returns>
    public static GuildRaidTokensResponse Compute(
        IReadOnlyList<GuildRaidTokensSeasonInput> seasons,
        GuildRaidSeasonCalendar? calendar,
        GuildRaidTokensSettings tokens,
        IReadOnlyCollection<GuildRaidTokensCount> counts,
        IReadOnlySet<string> rosterKeys,
        IReadOnlyDictionary<string, GuildRaidPlayerRef> players)
    {
        var columns = seasons.Select(season => new GuildRaidTokensSeason(
            season.Season,
            season.Final,
            calendar?.StartsAt(season.Season),
            calendar?.EndsAt(season.Season),
            calendar?.TokenDays,
            tokens.TokensPerSeason(calendar?.TokenDays))).ToList();
        var index = columns.Select((season, position) => (season.Season, position))
            .ToDictionary(entry => entry.Season, entry => entry.position);
        // Only the newest season can be live: an older one that isn't final is one whose last read failed.
        var live = columns is [.., { Final: false }] ? columns.Count - 1 : -1;

        // Counted as (tokens, bombs); a missing entry is a season without a recorded hit.
        var cellsByPlayer = new Dictionary<string, (int Tokens, int Bombs)?[]>(StringComparer.Ordinal);
        (int Tokens, int Bombs)?[] CellsOf(string key) =>
            cellsByPlayer.TryGetValue(key, out var cells) ? cells : cellsByPlayer[key] = new (int, int)?[columns.Count];

        foreach (var count in counts.Where(count => index.ContainsKey(count.Season) && players.ContainsKey(count.PlayerKey)))
        {
            var cells = CellsOf(count.PlayerKey);
            var position = index[count.Season];
            var current = cells[position] ?? (0, 0);
            cells[position] = (current.Tokens + count.Battle, current.Bombs + count.Bombs);
        }

        // A current member is in the guild now, so the live season shows their 0 rather than "no hits recorded".
        // Without a stored season there is no column to show, so there is no row either.
        foreach (var key in rosterKeys.Where(key => columns.Count > 0 && players.ContainsKey(key)))
        {
            var cells = CellsOf(key);
            if (live >= 0)
            {
                cells[live] ??= (0, 0);
            }
        }

        var finals = columns.Select(season => season.Final).ToList();
        var rows = cellsByPlayer
            .Select(entry => new GuildRaidTokensRow(
                players[entry.Key],
                [.. entry.Value.Select(cell => cell is { } value ? new GuildRaidTokensCell(value.Tokens, value.Bombs) : GuildRaidTokensCell.None)],
                Mean(entry.Value, finals, cell => cell.Tokens),
                Mean(entry.Value, finals, cell => cell.Bombs)))
            .OrderBy(row => row.Player.Label is null)
            .ThenBy(row => row.Player.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Player.PlayerId)
            .ToList();

        var guildCells = Enumerable.Range(0, columns.Count)
            .Select(position =>
            {
                var present = cellsByPlayer.Values.Select(cells => cells[position]).OfType<(int Tokens, int Bombs)>().ToList();
                return present.Count == 0
                    ? ((double Tokens, double Bombs)?)null
                    : (present.Average(cell => cell.Tokens), present.Average(cell => cell.Bombs));
            })
            .ToList();
        var guild = new GuildRaidTokensGuild(
            [.. guildCells.Select(cell => cell is { } value ? new GuildRaidTokensAverage(value.Tokens, value.Bombs) : GuildRaidTokensAverage.None)],
            Mean(guildCells, finals, cell => cell.Tokens),
            Mean(guildCells, finals, cell => cell.Bombs));

        return new GuildRaidTokensResponse(columns, rows, guild);
    }

    /// <summary>The rows <paramref name="access"/> may read: every row at Whole guild, the caller's own at Own and
    /// Own-and-aggregates, none at Guild aggregates. The guild row is kept at every level that reads.</summary>
    public static GuildRaidTokensResponse Shape(GuildRaidTokensResponse full, GuildRaidAccess access) =>
        full with
        {
            Players = access switch
            {
                GuildRaidAccess.WholeGuild => full.Players,
                GuildRaidAccess.Own or GuildRaidAccess.OwnAndAggregates => [.. full.Players.Where(row => row.Player.IsCaller)],
                _ => [],
            },
        };

    private static double? Mean<T>(IReadOnlyList<T?> cells, List<bool> finals, Func<T, double> value)
        where T : struct
    {
        var values = cells.Where((cell, position) => finals[position] && cell is not null).Select(cell => value(cell!.Value)).ToList();
        return values.Count == 0 ? null : values.Average();
    }
}
