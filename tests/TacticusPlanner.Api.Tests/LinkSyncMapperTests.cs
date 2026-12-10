using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.LinkSync;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Tests;

public sealed class LinkSyncMapperTests(GameCatalogApiFactory factory) : IClassFixture<GameCatalogApiFactory>
{
    private GameCatalogSnapshot Catalog => factory.Services.GetRequiredService<IGameCatalogProvider>().Current;

    [Fact]
    public void RegularCampaignGroupsUseTheGameIds()
    {
        var groups = Catalog.CampaignDefinitionViews.Select(group => group.GroupId).ToHashSet();
        Assert.Contains("campaign1", groups);
        Assert.Contains("mirror1", groups);
        Assert.Contains("elite1", groups);
        Assert.Contains("eliteMirror1", groups);
    }

    [Fact]
    public void IncursionNodesMapToTheirBattles()
    {
        var incursion = Catalog.IncursionViews[0];
        var tier = incursion.Tiers[0];
        var battleNodes = tier.Nodes.Where(node => node.Kind == "battle").Take(2).ToArray();
        var otherNode = tier.Nodes.First(node => node.Kind != "battle");
        var section = new LinkIncursionSection("hash", [
            new(incursion.MowId, [
                new(tier.Index, [
                    new(battleNodes[0].Index, 3),
                    new(battleNodes[1].Index, 1),
                    new(otherNode.Index, 2),
                    new(9999, 3),
                ]),
                new(9999, [new(0, 3)]),
            ]),
            new("notYetInCatalog", [new(0, [new(0, 3), new(1, 2)])]),
        ]);

        var mapping = LinkSyncMapper.MapIncursion(section, Catalog);

        Assert.Equal([incursion.MowId], mapping.CoveredMowIds);
        Assert.Contains(mapping.Records, record => record.BattleId == battleNodes[0].BattleId && record.Stars == 3);
        Assert.Equal(5, mapping.Skipped);
        Assert.All(mapping.Records, record => Assert.Equal(tier.Index, record.TierIndex));
    }

    [Fact]
    public void CampaignRecordsStaySparse()
    {
        var battles = Catalog.CampaignBattlesByGroup["campaign1"];
        var withLightning = battles.Where(battle => battle.LightningVictoryTurns is not null).Take(3).ToArray();
        var section = new LinkCampaignsSection("hash", [
            new("campaign1", [
                new(withLightning[0].BattleIndex, 3, true),
                new(withLightning[1].BattleIndex, 2, true),
                new(withLightning[2].BattleIndex, 3, false),
                new(9999, 3, true),
            ]),
        ]);

        var mapping = LinkSyncMapper.MapCampaigns(section, Catalog);

        Assert.Equal(2, mapping.Records.Count);
        var twoMedals = Assert.Single(mapping.Records, record => record.BattleId == withLightning[1].Id);
        Assert.Equal((2, (bool?)null), (twoMedals.Medals, twoMedals.LightningVictory));
        var missedLightning = Assert.Single(mapping.Records, record => record.BattleId == withLightning[2].Id);
        Assert.Equal((3, (bool?)false), (missedLightning.Medals, missedLightning.LightningVictory));
        Assert.Equal(1, mapping.Skipped);
        Assert.Equal(battles.Count, mapping.CoveredBattleIds.Count);
    }

    [Fact]
    public void BattlesWithoutLightningVictoryNeedNoRecordAtThreeMedals()
    {
        var battle = Catalog.CampaignBattlesByGroup.Values.SelectMany(group => group)
            .First(candidate => candidate.LightningVictoryTurns is null && candidate.Id.StartsWith('I'));
        var mapping = LinkSyncMapper.MapCampaigns(
            new LinkCampaignsSection("hash", [new(battle.CampaignGroupId, [new(battle.BattleIndex, 3, false)])]),
            Catalog);

        Assert.Empty(mapping.Records);
    }

    [Fact]
    public void CampaignEventGroupsAreSkipped()
    {
        var eventGroup = Catalog.CampaignDefinitionViews
            .First(group => string.Equals(group.ReleaseType, "event", StringComparison.OrdinalIgnoreCase));
        var mapping = LinkSyncMapper.MapCampaigns(
            new LinkCampaignsSection("hash", [new(eventGroup.GroupId, [new(0, 1, false)])]),
            Catalog);

        Assert.Empty(mapping.Records);
        Assert.Empty(mapping.CoveredBattleIds);
        Assert.Equal(1, mapping.Skipped);
    }

    [Theory]
    [InlineData(1, "Stone", 1)]
    [InlineData(3, "Stone", 3)]
    [InlineData(4, "Iron", 1)]
    [InlineData(18, "Diamond", 3)]
    [InlineData(19, "Adamantine", 1)]
    [InlineData(21, "Adamantine", 3)]
    public void OnslaughtLinearTierMapsToSectorAndTier(int highestUnlockedTier, string sector, int tier)
    {
        var record = Assert.Single(LinkSyncMapper.MapOnslaught(
            new LinkOnslaughtSection("hash", [new("imperial", highestUnlockedTier)])));

        Assert.Equal(("Imperial", sector, tier), (record.Alliance, record.Sector, record.Tier));
    }
}
