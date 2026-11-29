using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog;

namespace TacticusPlanner.Api.Tests;

/// <summary>The encounters a guild notes modifiers on (<c>guild-raid-settings</c>).</summary>
public sealed class GuildRaidEncountersTests(GameCatalogApiFactory factory) : IClassFixture<GameCatalogApiFactory>
{
    [Fact]
    public void ACatalogSeasonListsItsLegendaryAndMythicEncountersInFightOrder()
    {
        var season = factory.Services.GetRequiredService<IGameCatalogProvider>().Current.RaidBossesView
            .Seasons["guild_boss_season_config_1"];
        var expected = season.Tiers
            .Where(tier => tier.Tier >= 4)
            .Sum(tier => tier.Sets.Sum(set => set.Encounters.Count));

        var encounters = GuildRaidEncounters.LegendaryAndMythic(season);

        Assert.Equal(expected, encounters.Count);
        Assert.Equal([GuildRaidDifficulty.Legendary, GuildRaidDifficulty.Mythic], encounters.Select(item => item.Difficulty).Distinct());
        Assert.Equal(
            encounters.OrderBy(item => item.Difficulty).ThenBy(item => item.Set).ThenBy(item => item.EncounterIndex),
            encounters);
        // One main boss and its two primes per set.
        Assert.All(encounters.GroupBy(item => (item.Difficulty, item.Set)), set =>
        {
            Assert.Single(set, item => item.EncounterType == GuildRaidEncounterType.Boss);
            Assert.Equal(2, set.Count(item => item.EncounterType == GuildRaidEncounterType.SideBoss));
        });
        var firstBoss = season.Tiers.Single(tier => tier.Tier == 4).Sets.OrderBy(set => set.Set).First()
            .Encounters.Single(encounter => encounter.EncounterType == "Boss");
        Assert.Contains(encounters, item => item.Difficulty == GuildRaidDifficulty.Legendary
            && item.EncounterIndex == firstBoss.EncounterIndex && item.UnitSetId == firstBoss.UnitSetId);
    }

    [Fact]
    public void AConfigTheCatalogLacksListsNothing() => Assert.Empty(GuildRaidEncounters.LegendaryAndMythic(null));
}
