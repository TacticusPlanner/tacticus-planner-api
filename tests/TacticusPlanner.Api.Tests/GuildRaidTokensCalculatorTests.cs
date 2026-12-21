using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids;

namespace TacticusPlanner.Api.Tests;

/// <summary>The Tokens table (spec: guild-raid-tokens).</summary>
public sealed class GuildRaidTokensCalculatorTests
{
    private static readonly GuildRaidSeasonCalendar Calendar = new(new DateTimeOffset(2026, 10, 21, 10, 0, 0, TimeSpan.Zero), 112, 14, 13);

    private static readonly GuildRaidPlayerRef A = new(Guid.NewGuid(), "A", true, false);
    private static readonly GuildRaidPlayerRef B = new(Guid.NewGuid(), "B", false, false);
    private static readonly GuildRaidPlayerRef C = new(Guid.NewGuid(), "C", false, true);

    private static readonly Dictionary<string, GuildRaidPlayerRef> Players = new(StringComparer.Ordinal)
    {
        ["a"] = A,
        ["b"] = B,
        ["c"] = C,
    };

    private static readonly GuildRaidTokensSeasonInput[] WorkedSeasons = [new(113, true), new(114, true), new(115, false)];

    /// <summary>The spec's worked example: A spends in every season, B (a current member) joined for 114 and has not hit
    /// in the live season, C left after 113. One of A's 24 battle hits in 114 is a killing blow; it still spends a
    /// token.</summary>
    private static readonly GuildRaidTokensCount[] WorkedCounts =
    [
        new(113, "a", 28, 3),
        new(114, "a", 24, 2),
        new(115, "a", 12, 1),
        new(114, "b", 20, 1),
        new(113, "c", 22, 0),
    ];

    [Fact]
    public void WorkedExample()
    {
        var result = GuildRaidTokensCalculator.Compute(
            WorkedSeasons, Calendar, GuildRaidTokensSettings.Default, WorkedCounts, Roster("a", "b"), Players);

        Assert.Equal([113, 114, 115], result.Seasons.Select(season => season.Season));
        Assert.All(result.Seasons, season => Assert.Equal((14, 28), (season.TokenDays!.Value, season.TokensPerSeason)));
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), result.Seasons[2].StartsAt);

        var (a, b, c) = (Row(result, A), Row(result, B), Row(result, C));
        Assert.Equal([new(28, 3), new(24, 2), new(12, 1)], a.Cells);
        Assert.Equal((26.0, 2.5), (a.AverageTokens!.Value, a.AverageBombs!.Value));
        Assert.Equal([GuildRaidTokensCell.None, new(20, 1), new(0, 0)], b.Cells);
        Assert.Equal((20.0, 1.0), (b.AverageTokens!.Value, b.AverageBombs!.Value));
        Assert.Equal([new(22, 0), GuildRaidTokensCell.None, GuildRaidTokensCell.None], c.Cells);
        Assert.Equal((22.0, 0.0), (c.AverageTokens!.Value, c.AverageBombs!.Value));

        Assert.Equal([new(25, 1.5), new(22, 1.5), new(6, 0.5)], result.Guild.Cells);
        // The guild's averages come from the final seasons only.
        Assert.Equal((23.5, 1.5), (result.Guild.AverageTokens!.Value, result.Guild.AverageBombs!.Value));
        Assert.Equal([A, B, C], result.Players.Select(row => row.Player));
    }

    [Fact]
    public void LevelsKeepTheGuildRowAndShapeThePlayers()
    {
        var full = GuildRaidTokensCalculator.Compute(
            WorkedSeasons, Calendar, GuildRaidTokensSettings.Default, WorkedCounts, Roster("a", "b"), Players);

        Assert.Equal(3, GuildRaidTokensCalculator.Shape(full, GuildRaidAccess.WholeGuild).Players.Count);
        Assert.Equal([A], GuildRaidTokensCalculator.Shape(full, GuildRaidAccess.OwnAndAggregates).Players.Select(row => row.Player));
        Assert.Equal([A], GuildRaidTokensCalculator.Shape(full, GuildRaidAccess.Own).Players.Select(row => row.Player));
        var unconfirmed = GuildRaidTokensCalculator.Shape(full, GuildRaidAccess.GuildAggregates);
        Assert.Empty(unconfirmed.Players);
        Assert.Equal(full.Guild, unconfirmed.Guild);
    }

    [Fact]
    public void PerDayTokensCountTheWholeCycle()
    {
        var tokens = new GuildRaidTokensSettings { Mode = GuildRaidTokensMode.PerDay, PerDay = 2 };

        var result = GuildRaidTokensCalculator.Compute([new(115, false)], Calendar, tokens, [], Roster(), Players);

        Assert.Equal(2 * 14, result.Seasons.Single().TokensPerSeason);
    }

    [Fact]
    public void WithoutACalendarSeasonsHaveNoDatesAndPerDayFallsBackToPerSeason()
    {
        var tokens = new GuildRaidTokensSettings { Mode = GuildRaidTokensMode.PerDay, PerSeason = 30, PerDay = 2 };

        var season = GuildRaidTokensCalculator.Compute([new(115, false)], null, tokens, [], Roster(), Players).Seasons.Single();

        Assert.Equal((null, null, null, 30), (season.StartsAt, season.EndsAt, season.TokenDays, season.TokensPerSeason));
    }

    [Fact]
    public void WithoutALiveSeasonACurrentMemberWithoutHitsHasOnlyEmptyCells()
    {
        var result = GuildRaidTokensCalculator.Compute(
            [new(113, true), new(114, true)], Calendar, GuildRaidTokensSettings.Default, [], Roster("b"), Players);

        var b = Row(result, B);
        Assert.Equal([GuildRaidTokensCell.None, GuildRaidTokensCell.None], b.Cells);
        Assert.Null(b.AverageTokens);
        Assert.Equal([GuildRaidTokensAverage.None, GuildRaidTokensAverage.None], result.Guild.Cells);
        Assert.Null(result.Guild.AverageTokens);
    }

    /// <summary>A failed last read leaves an ended season not final; it must not read as live.</summary>
    [Fact]
    public void AnOlderSeasonThatIsNotFinalIsNotLive()
    {
        var result = GuildRaidTokensCalculator.Compute(
            [new(113, false), new(114, true)], Calendar, GuildRaidTokensSettings.Default,
            [new(113, "a", 20, 1), new(114, "a", 28, 2)], Roster("a", "b"), Players);

        Assert.Equal([GuildRaidTokensCell.None, GuildRaidTokensCell.None], Row(result, B).Cells);
        Assert.Equal([new(20, 1), new(28, 2)], result.Guild.Cells);
        Assert.Equal(28.0, Row(result, A).AverageTokens);
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(23, 28, true)]
    [InlineData(28, 28, true)]
    [InlineData(-1, 26, false)]
    [InlineData(27, 26, false)]
    [InlineData(23, 29, false)]
    public void BandsAreInOrderAndWithinTheMaximum(int warnBelow, int fullSpendAt, bool valid) =>
        Assert.Equal(valid, GuildRaidTokensSettings.BandsAreValid(warnBelow, fullSpendAt, 28));

    [Fact]
    public void NoSeasonGivesAnEmptyTable()
    {
        var result = GuildRaidTokensCalculator.Compute([], Calendar, GuildRaidTokensSettings.Default, [], Roster("a", "b"), Players);

        Assert.Empty(result.Seasons);
        Assert.Empty(result.Guild.Cells);
        // Current members have no column to show, so they have no row either.
        Assert.Empty(result.Players);
    }

    [Fact]
    public void CurrentMembersKeepTheirRowsWhenEveryStoredSeasonIsFinal()
    {
        var result = GuildRaidTokensCalculator.Compute(
            [new(114, true)], Calendar, GuildRaidTokensSettings.Default, [], Roster("a"), Players);

        var row = Assert.Single(result.Players);
        Assert.Equal(Players["a"], row.Player);
        Assert.Equal([GuildRaidTokensCell.None], row.Cells);
    }

    private static GuildRaidTokensRow Row(GuildRaidTokensResponse result, GuildRaidPlayerRef player) =>
        result.Players.Single(row => row.Player == player);

    private static HashSet<string> Roster(params string[] keys) => new(keys, StringComparer.Ordinal);
}
