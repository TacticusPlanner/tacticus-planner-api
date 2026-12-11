using TacticusPlanner.Api.Features.Guilds;

namespace TacticusPlanner.Api.Tests;

public sealed class GuildRaidFilterQueryTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-4000-8000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-4000-8000-00000000000b");

    [Fact]
    public void ExcludedPlayersMixRepeatedAndCommaSeparatedValues()
    {
        Assert.True(GuildRaidFilterQuery.TryParseExcludedPlayers([$" {B} ,{A}", $"{A}", ",,"], out var players));
        Assert.Equal([A, B], players);
    }

    [Fact]
    public void NoExcludedPlayersIsAnEmptyList()
    {
        Assert.True(GuildRaidFilterQuery.TryParseExcludedPlayers(null, out var none));
        Assert.Empty(none);
        Assert.True(GuildRaidFilterQuery.TryParseExcludedPlayers(["", " , "], out var blank));
        Assert.Empty(blank);
    }

    [Theory]
    [InlineData("kraken")]
    [InlineData("00000000-0000-4000-8000-00000000000a,kraken")]
    public void AMalformedIdRefusesTheWholeValue(string value)
    {
        Assert.False(GuildRaidFilterQuery.TryParseExcludedPlayers([value], out var players));
        Assert.Empty(players);
    }

    [Fact]
    public void MoreThanTheCapOfDistinctIdsIsRefused()
    {
        var ids = Enumerable.Range(0, GuildRaidFilterQuery.MaxExcludedPlayers + 1).Select(_ => Guid.NewGuid().ToString()).ToList();

        Assert.True(GuildRaidFilterQuery.TryParseExcludedPlayers(ids[..^1], out var atCap));
        Assert.Equal(GuildRaidFilterQuery.MaxExcludedPlayers, atCap.Count);
        Assert.False(GuildRaidFilterQuery.TryParseExcludedPlayers(ids, out _));
        // Repeats count once.
        Assert.True(GuildRaidFilterQuery.TryParseExcludedPlayers([.. Enumerable.Repeat(A.ToString(), 500)], out var repeated));
        Assert.Equal([A], repeated);
    }
}
