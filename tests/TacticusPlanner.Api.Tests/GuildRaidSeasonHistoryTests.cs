using TacticusPlanner.Api.Features.Guilds;

namespace TacticusPlanner.Api.Tests;

/// <summary>Loadable past seasons (spec: guild-raid-season-history, "The listing stops where Tacticus stops").</summary>
public sealed class GuildRaidSeasonHistoryTests
{
    [Fact]
    public void TheRecordedListDoesNotNarrowTheWindow() =>
        Assert.Equal([.. Enumerable.Range(104, 10).Reverse()], GuildRaidSeasonHistory.Loadable([114, 115], [.. Enumerable.Range(108, 8)], null));

    // Tacticus's list held only the current and the previous season, yet served 113 and 112 (seen live).
    [Fact]
    public void AListOfTheTwoNewestSeasonsKeepsTheWholeWindow() =>
        Assert.Equal([.. Enumerable.Range(104, 11).Reverse()], GuildRaidSeasonHistory.Loadable([115], [114, 115], null));

    [Fact]
    public void TheRecordedListAddsSeasonsBelowTheWindow() =>
        Assert.Equal([.. Enumerable.Range(104, 11).Reverse().Append(100)], GuildRaidSeasonHistory.Loadable([115], [100, 115], null));

    [Fact]
    public void WithoutAList() =>
        Assert.Equal([.. Enumerable.Range(104, 11).Reverse()], GuildRaidSeasonHistory.Loadable([115], null, null));

    [Fact]
    public void BelowTheFloor() =>
        Assert.Equal([114, 113, 112, 111, 110, 109, 108], GuildRaidSeasonHistory.Loadable([115], null, 107));

    [Fact]
    public void AGuildWithNoStoredSeasonHasNone() =>
        Assert.Empty(GuildRaidSeasonHistory.Loadable([], [.. Enumerable.Range(108, 8)], null));

    [Fact]
    public void AListHoldingOnlyTheCurrentSeasonFallsBackToTheWindow() =>
        Assert.Equal([.. Enumerable.Range(104, 11).Reverse()], GuildRaidSeasonHistory.Loadable([115], [115], null));

    [Fact]
    public void StoredSeasonsAndSeasonsBeforeTheFirstAreLeftOut() =>
        Assert.Equal([5, 3, 2, 1], GuildRaidSeasonHistory.Loadable([4, 6], null, null));
}
