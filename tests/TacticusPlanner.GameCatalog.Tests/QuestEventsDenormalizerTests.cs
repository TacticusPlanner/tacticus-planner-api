using System.Text.Json;
using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

// The game rotates its quests every update, so shipped-data tests check what holds for every quest and the
// denormalizer's rules run on a made-up quest.
public sealed class QuestEventsDenormalizerTests
{
    private static readonly GameCatalogCompilation Snapshot = GameCatalogCompiler.Compile();

    private static GameCatalogRawQuestBattle RawBattle(string number, params GameCatalogRawQuestEnemy[] enemies) => new(
        number,
        "C1_01",
        2,
        4,
        3,
        new GameCatalogRawQuestLoot(new GameCatalogRawQuestLootReward("upgArmC002", 3, 4)),
        enemies,
        [new GameCatalogRawQuestObjective("MaxHits", JsonDocument.Parse("3").RootElement, 100), new GameCatalogRawQuestObjective("UseNoSummons", null, 100)]);

    private static GameCatalogQuestEventView Build(params GameCatalogRawQuestTier[] tiers) => Assert.Single(GameCatalogDenormalizer.BuildQuestEvents(
        [new GameCatalogRawQuestEvent("astarCyrus", ["Ultramarines"], ["BlackLegion"], tiers, new GameCatalogQuestTokens(6, 7200, 1, 50), new GameCatalogQuestScorePoints(100, 100))]));

    [Fact]
    public void ShippedQuestsServeSeventeenBattlesFromCommonToMythic()
    {
        Assert.NotEmpty(Snapshot.QuestEventViews);
        Assert.Equal(
            Snapshot.QuestEventViews.Select(quest => quest.FeaturedCharacterId).Order(StringComparer.Ordinal),
            Snapshot.QuestEventViews.Select(quest => quest.FeaturedCharacterId));
        Assert.All(Snapshot.QuestEventViews, quest =>
        {
            Assert.Equal(Enumerable.Range(1, 17), quest.Battles.Select(battle => battle.Number));
            Assert.Equal("Common", quest.Battles[0].Tier);
            Assert.Equal("Mythic", quest.Battles[^1].Tier);
            Assert.All(quest.Battles, battle => Assert.InRange(battle.DeploySlots, 1, 5));
        });
    }

    [Fact]
    public void ShippedQuestsMatchTheirRawBattles()
    {
        foreach (var raw in Snapshot.QuestEvents)
        {
            var served = Snapshot.QuestEventViews.Single(quest => quest.FeaturedCharacterId == raw.UnitId);
            var rawBattles = raw.Tiers.SelectMany(tier => tier.Battles).OrderBy(battle => int.Parse(battle.BattleNr, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

            Assert.Equal(rawBattles.Select(battle => (battle.BoardId, battle.SpawnPointsSet, battle.DeploySlots)), served.Battles.Select(battle => (battle.BoardId, battle.SpawnPointsSet, battle.DeploySlots)));
            Assert.Equal(rawBattles.Select(battle => battle.Enemies.Count), served.Battles.Select(battle => battle.Enemies.Sum(enemy => enemy.Count)));
        }
    }

    [Fact]
    public void ABattleGroupsTheSameNpcAtTheSameIndexAndKeepsOtherIndexesApart()
    {
        var quest = Build(new GameCatalogRawQuestTier(0,
        [
            RawBattle("1", new GameCatalogRawQuestEnemy("blackBoss", 2), new GameCatalogRawQuestEnemy("blackNpc", 8), new GameCatalogRawQuestEnemy("blackNpc", 5), new GameCatalogRawQuestEnemy("blackNpc", 5), new GameCatalogRawQuestEnemy("blackNpc", 8), new GameCatalogRawQuestEnemy("powupArmor", null)),
        ]));

        Assert.Equal(
            [new GameCatalogQuestEnemyView("blackBoss", 2, 1), new GameCatalogQuestEnemyView("blackNpc", 8, 2), new GameCatalogQuestEnemyView("blackNpc", 5, 2), new GameCatalogQuestEnemyView("powupArmor", 1, 1)],
            quest.Battles[0].Enemies);
    }

    [Fact]
    public void BattlesAreNumberedAcrossTiersWithTheirRarityAndPosition()
    {
        var quest = Build(
            new GameCatalogRawQuestTier(5, [RawBattle("3", new GameCatalogRawQuestEnemy("blackNpc", 1))]),
            new GameCatalogRawQuestTier(0, [RawBattle("1", new GameCatalogRawQuestEnemy("blackNpc", 1)), RawBattle("2", new GameCatalogRawQuestEnemy("blackNpc", 1))]));

        Assert.Equal([(1, "Common", 1), (2, "Common", 2), (3, "Mythic", 1)], quest.Battles.Select(battle => (battle.Number, battle.Tier, battle.TierPosition)));
        Assert.Equal(new GameCatalogQuestLootView("upgArmC002", 3, 4), quest.Battles[0].Loot);
    }

    [Fact]
    public void ANumericHitTargetIsServedAsAString()
    {
        Assert.Equal("3", GameCatalogDenormalizer.QuestObjectiveTarget(JsonDocument.Parse("3").RootElement));
        Assert.Equal(
            [new GameCatalogQuestObjectiveView("MaxHits", "3", 100), new GameCatalogQuestObjectiveView("UseNoSummons", null, 100)],
            Build(new GameCatalogRawQuestTier(0, [RawBattle("1", new GameCatalogRawQuestEnemy("blackNpc", 1))])).Battles[0].Objectives);
    }

    [Fact]
    public void EveryShippedQuestServesItsBundle()
    {
        Assert.All(Snapshot.QuestEventViews, quest =>
        {
            var bundle = Assert.IsType<GameCatalogQuestBundle>(quest.Bundle);
            Assert.True(bundle.PriceCents > 0 && bundle.ShardsPerMedal > 0, quest.FeaturedCharacterId);
            Assert.StartsWith("heroAscensionOrb", bundle.Rewards[0].Type, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void CratesAreSeventeenWithTheLastAtEightThousandEightHundred()
    {
        Assert.Equal(Enumerable.Range(1, 17), Snapshot.QuestCrateViews.Select(crate => crate.Number));
        Assert.Equal(8800, Snapshot.QuestCrateViews[^1].Points);
        Assert.Contains(new GameCatalogQuestCrateReward("AbilityBadge", 1, 1, "Mythic", "Mythic"), Snapshot.QuestCrateViews[^1].Rewards);
    }
}
