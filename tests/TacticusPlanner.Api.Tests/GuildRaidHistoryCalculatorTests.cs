using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Api.Tests;

/// <summary>The History figures (spec: guild-raid-history).</summary>
public sealed class GuildRaidHistoryCalculatorTests
{
    private const double Tolerance = 1e-9;
    private const string Mortarion = "guildBossAvatarMortarion";

    private static readonly GuildRaidSummaryFilter Automatic = new(
        [], true, GuildRaidEncounterFilter.All, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude, []);

    private static readonly Dictionary<string, GuildRaidPlayerRef> Players = new[] { "A", "B", "C", "D" }
        .ToDictionary(key => key, key => new GuildRaidPlayerRef(Guid.NewGuid(), key, key == "B", key == "D"));

    [Fact]
    public void WorkedExample()
    {
        var history = Compute(
            Season(114,
                Hits("A", 200, 2), Hits("B", 100),
                Hits("A", 300, difficulty: GuildRaidDifficulty.Mythic), Hits("B", 100, difficulty: GuildRaidDifficulty.Mythic)),
            Season(115, Hits("B", 40)));

        Assert.Equal([114, 115], history.Seasons.Select(season => season.Season));
        Assert.Equal((3.5 / 3 + 0.75) / 2, history.Seasons[0].Median!.Value, Tolerance);
        Assert.Equal((2, true), (history.Seasons[0].RankedPlayers, history.Seasons[0].Matched));
        Assert.Equal(["A", "B"], history.Players.Select(row => row.Player.Label));
        AssertCell(3.5 / 3, 3, 1, history.Players[0].Cells[0]);
        Assert.Equal(GuildRaidHistoryCell.None, history.Players[0].Cells[1]);
        AssertCell(0.75, 2, 2, history.Players[1].Cells[0]);
        AssertCell(1.0, 1, 1, history.Players[1].Cells[1]);
    }

    [Fact]
    public void AnOddMedianIsTheMiddleValueAndTiesShareARank()
    {
        // The average is 100: PIs 1.4, 0.8 and 0.8.
        var history = Compute(Season(114, Hits("A", 140), Hits("B", 80), Hits("C", 80)));

        Assert.Equal(0.8, history.Seasons[0].Median!.Value, Tolerance);
        Assert.Equal([1, 2, 2], history.Players.Select(row => row.Cells[0].Rank!.Value));
    }

    [Fact]
    public void TheRankAfterATieSkipsTheTiedPlayers()
    {
        var history = Compute(Season(114, Hits("A", 120), Hits("B", 120), Hits("C", 60)));

        Assert.Equal([1, 1, 3], history.Players.Select(row => row.Cells[0].Rank!.Value));
    }

    [Fact]
    public void PlayersWithTheSamePiOverDifferentHitCountsShareARank()
    {
        const int damage = 1_000_001;
        var history = Compute(Season(
            114, Hits("A", damage), Hits("B", damage), Hits("B", damage), Hits("B", damage), Hits("C", 5 * damage)));

        Assert.Equal([2, 2, 1], history.Players.Select(row => row.Cells[0].Rank!.Value));
    }

    [Fact]
    public void AnEnemyAveragingZeroGivesNoPiAndNoRow()
    {
        var history = Compute(
            Season(114, Hits("A", 0), Hits("B", 0)),
            Season(115, Hits("B", 100), Hits("C", 0, set: 1)));

        Assert.Equal((true, (double?)null, 0),
            (history.Seasons[0].Matched, history.Seasons[0].Median, history.Seasons[0].RankedPlayers!.Value));
        // B has a PI in 115, so they have a row; their hit without a PI in 114 still counts as a hit.
        var row = Assert.Single(history.Players);
        Assert.Equal(new GuildRaidHistoryCell(null, 1, null), row.Cells[0]);
        AssertCell(1.0, 1, 1, row.Cells[1]);
        Assert.Equal(1, history.Seasons[1].RankedPlayers);
    }

    [Fact]
    public void PickedPairsApplyToEverySeasonAndAnotherSeasonIsUnmatched()
    {
        const string magnus = "guildBossMagnus";
        var filter = Automatic with { Automatic = false, Bosses = [new(magnus, GuildRaidDifficulty.Legendary)] };

        var history = Compute(filter,
            Season(113, Hits("A", 100)),
            Season(115, Hits("A", 100), Hits("B", 100, set: 1, unit: magnus)));

        Assert.Equal([(false, null), (true, 1.0)], history.Seasons.Select(season => (season.Matched, season.Median)));
        Assert.Equal("B", Assert.Single(history.Players).Player.Label);
    }

    [Fact]
    public void KillsAndBombsAreLeftOutByDefault()
    {
        var history = Compute(Season(114,
            Hits("A", 100), Hits("A", 9000, kill: true), Hits("B", 9000, damageType: GuildRaidDamageType.Bomb)));

        AssertCell(1.0, 1, 1, Assert.Single(history.Players).Cells[0]);
    }

    [Fact]
    public void ShapeCutsRowsAndRanksButKeepsWholeGuildFigures()
    {
        var full = Compute(Season(114, Hits("A", 150), Hits("B", 50)));

        Assert.Same(full, GuildRaidHistoryCalculator.Shape(full, GuildRaidAccess.WholeGuild));
        foreach (var access in new[] { GuildRaidAccess.OwnAndAggregates, GuildRaidAccess.Own })
        {
            var own = GuildRaidHistoryCalculator.Shape(full, access);
            var row = Assert.Single(own.Players);
            Assert.True(row.Player.IsCaller);
            Assert.Equal(new GuildRaidHistoryCell(0.5, 1, null), row.Cells[0]);
            Assert.Equal((1.0, (int?)null), (own.Seasons[0].Median!.Value, own.Seasons[0].RankedPlayers));
        }

        var aggregates = GuildRaidHistoryCalculator.Shape(full, GuildRaidAccess.GuildAggregates);
        Assert.Empty(aggregates.Players);
        Assert.Equal((1.0, (int?)null), (aggregates.Seasons[0].Median!.Value, aggregates.Seasons[0].RankedPlayers));
    }

    [Fact]
    public void AGuildWithoutSeasonsHasNothing()
    {
        var history = Compute();

        Assert.Empty(history.Seasons);
        Assert.Empty(history.Players);
    }

    private static void AssertCell(double pi, int hits, int rank, GuildRaidHistoryCell cell)
    {
        Assert.Equal(pi, cell.Pi!.Value, Tolerance);
        Assert.Equal((hits, rank), (cell.Hits, cell.Rank));
    }

    private static GuildRaidHistoryResponse Compute(params GuildRaidHistorySeasonInput[] seasons) => Compute(Automatic, seasons);

    private static GuildRaidHistoryResponse Compute(GuildRaidSummaryFilter filter, params GuildRaidHistorySeasonInput[] seasons) =>
        GuildRaidHistoryCalculator.Compute(seasons, null, filter, Players);

    private static GuildRaidHistorySeasonInput Season(int season, params GuildRaidHistoryHits[] hits) => new(season, true, null, hits);

    private static GuildRaidHistoryHits Hits(
        string player, long damage, int hits = 1, GuildRaidDifficulty difficulty = GuildRaidDifficulty.Legendary, int set = 0,
        string unit = Mortarion, GuildRaidDamageType damageType = GuildRaidDamageType.Battle, bool kill = false) =>
        new(player, difficulty, set, 0, GuildRaidEncounterType.Boss, unit, damageType, kill, hits, damage);
}
