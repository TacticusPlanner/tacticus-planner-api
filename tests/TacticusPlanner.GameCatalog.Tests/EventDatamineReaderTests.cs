using System.Text.Json;
using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class EventDatamineReaderTests
{
    private static readonly int[] HeroRewardSteps = [1, 2, 4, 5, 7, 8, 10, 11, 14, 15, 18, 19];

    private static DatamineOnslaught Onslaught(Func<int, string>? shards = null, params (int Round, string Reward)[] rounds) =>
        new(
            [new DatamineOnslaughtTier(1)],
            [.. rounds.SelectMany(round => new[]
            {
                new DatamineOnslaughtWave(1, round.Round, new Dictionary<string, string> { ["Imperial"] = round.Reward.Replace("_X", "_Chaos", StringComparison.Ordinal) }),
                new DatamineOnslaughtWave(1, round.Round, new Dictionary<string, string> { ["Chaos"] = round.Reward.Replace("_X", "_Xenos", StringComparison.Ordinal) }),
            })],
            [.. HeroRewardSteps.Select(step => new DatamineOnslaughtHeroRewards(
                1, step, [shards?.Invoke(step) ?? (step >= 15 ? "mythicShards_[heroId]:1-2" : $"shards_[heroId]:{step}-{step + 1}")]))]);

    private static T Datamine<T>(string path)
    {
        using var stream = DatamineFiles.Open(path);
        return JsonSerializer.Deserialize<T>(stream, JsonSerializerOptions.Web)!;
    }

    private static IReadOnlyList<GameCatalogHseScoring> ReadShippedHseScoring(List<DatamineHomeScreenEvent> events) =>
        GameCatalogDenormalizer.ReadDatamineHseScoring(
            events,
            Datamine<Dictionary<string, List<DatamineTieredProgressReward>>>(GameCatalogDenormalizer.DatamineTieredProgressRewardsPath),
            Datamine<Dictionary<string, DatamineAbility?>>(GameCatalogDenormalizer.DatamineAbilitiesPath));

    [Fact]
    public void AnOnslaughtTierTakesTheTopStepOfEachRarityAndSumsItsRoundBadges()
    {
        var reward = Assert.Single(GameCatalogDenormalizer.ReadDatamineOnslaughtRewards(
            Onslaught(null, (1, "abilityTokenCommon_X"), (3, "abilityTokenUncommon_X:2"), (4, "abilityTokenCommon_X"))));

        Assert.Equal(("Stone-1", "Stone", 1), (reward.Id, reward.Sector, reward.Tier));
        Assert.Equal([(2, 3), (5, 6), (8, 9), (11, 12), (14, 15)], reward.Regular.Select(range => (range.Min, range.Max)));
        Assert.Equal((1, 2), (reward.Mythic.Min, reward.Mythic.Max));
        Assert.Equal([new GameCatalogAmountByRarity("Common", 2), new GameCatalogAmountByRarity("Uncommon", 2)], reward.Badges);
    }

    [Fact]
    public void AnOnslaughtRoundWhoseWavesDisagreeFails()
    {
        var onslaught = Onslaught(null, (1, "abilityTokenCommon_X"));
        onslaught = onslaught with
        {
            TierWaves = [.. onslaught.TierWaves, new DatamineOnslaughtWave(1, 1, new Dictionary<string, string> { ["Xenos"] = "abilityTokenRare_Imperial" })],
        };

        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineOnslaughtRewards(onslaught));

        Assert.Contains("onslaught-rewards", error.Message, StringComparison.Ordinal);
        Assert.Contains("round 1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOnslaughtTierWithoutAShardRewardFails()
    {
        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineOnslaughtRewards(
            Onslaught(step => step == 8 ? "gold:100" : $"shards_[heroId]:{step}", (1, "abilityTokenCommon_X"))));

        Assert.Contains("progression index 8", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void QuestEventsReadTheEnemyFactionDropsAndEnemies()
    {
        var battle = new DatamineLinearHeroBattle(
            "1", "C3_70", 6, 4, 3, new DatamineLinearHeroLoot("upgDmgC001%3/4"), ["necroNpc1Warrior:2", "PowerUp"], []);
        var quests = GameCatalogDenormalizer.ReadDatamineQuestEvents(
            [new DatamineLinearHeroEvent("astarCyrus", """{"enemyFaction":"Necrons"}""", ["Ultramarines"], [new DatamineLinearHeroTier(0, [battle])], 6, 7200, 1, 50, new GameCatalogQuestScorePoints(100, 100))]);

        var quest = Assert.Single(quests);
        Assert.Equal(["Necrons"], quest.EnemyFactions);
        var served = Assert.Single(Assert.Single(quest.Tiers).Battles);
        Assert.Equal(("upgDmgC001", 3, 4), (served.Loot.Reward.UpgradeId, served.Loot.Reward.Num, served.Loot.Reward.Denom));
        Assert.Equal([("necroNpc1Warrior", (int?)2), ("PowerUp", null)], served.Enemies.Select(enemy => (enemy.Name, enemy.ProgressionIndex)));
        Assert.Equal(4, served.DeploySlots);
    }

    [Fact]
    public void QuestDeploySlotsAreCappedAtTheBoardsPlayerHexes()
    {
        // Parasite of Mortrex battle 15: spawnpoints 5, but set 1 of its board has 4 player hexes.
        var battle = new DatamineLinearHeroBattle(
            "15", "Infested_SyncPvp_Arctic_05", 1, 5, 3, new DatamineLinearHeroLoot("upgDmgC001%3/4"), ["necroNpc1Warrior:2"], []);
        var otherSet = new DatamineBoardSpawnPointSet([new DatamineBoardSpawnPointGroup(0, [.. Enumerable.Range(0, 5).Select(column => new DatamineBoardSpawnPoint(column, 0))])]);
        var battleSet = new DatamineBoardSpawnPointSet(
        [
            new DatamineBoardSpawnPointGroup(0, [.. Enumerable.Range(0, 4).Select(column => new DatamineBoardSpawnPoint(column, 9))]),
            new DatamineBoardSpawnPointGroup(1, [.. Enumerable.Range(0, 11).Select(column => new DatamineBoardSpawnPoint(column % 7, 4))]),
        ]);
        var board = new DatamineBoard(new DatamineBoardConfiguration("Infested_SyncPvp_Arctic_05", 7, 10, [], [otherSet, battleSet]), null);
        var quest = new DatamineLinearHeroEvent(
            "tyranParasite", """{"enemyFaction":"Necrons"}""", ["Tyranids"], [new DatamineLinearHeroTier(4, [battle, battle with { BattleNr = "16", Spawnpoints = 3 }])], 6, 7200, 1, 50, new GameCatalogQuestScorePoints(100, 100));

        var battles = Assert.Single(GameCatalogDenormalizer.ReadDatamineQuestEvents([quest], loadBoard: _ => board)).Tiers.Single().Battles;

        Assert.Equal([4, 3], battles.Select(served => served.DeploySlots));
    }

    [Fact]
    public void AQuestSpawnSetPastTheBoardKeepsItsSpawnpointsOnlyWhileBoardsMayLag()
    {
        // An Android datamine keeps the last PC build's boards, which may not have a new battle's spawn set yet.
        var battle = new DatamineLinearHeroBattle(
            "1", "C1_01", 1, 4, 3, new DatamineLinearHeroLoot("upgDmgC001%3/4"), ["necroNpc1Warrior:2"], []);
        var set = new DatamineBoardSpawnPointSet([new DatamineBoardSpawnPointGroup(0, [new DatamineBoardSpawnPoint(0, 0)])]);
        var board = new DatamineBoard(new DatamineBoardConfiguration("C1_01", 7, 10, [], [set]), null);
        var quest = new DatamineLinearHeroEvent(
            "astarCyrus", """{"enemyFaction":"Necrons"}""", ["Ultramarines"], [new DatamineLinearHeroTier(0, [battle])], 6, 7200, 1, 50, new GameCatalogQuestScorePoints(100, 100));

        var lagging = Assert.Single(GameCatalogDenormalizer.ReadDatamineQuestEvents([quest], loadBoard: _ => board, boardsMayLag: true));
        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineQuestEvents([quest], loadBoard: _ => board));

        Assert.Equal(4, lagging.Tiers.Single().Battles.Single().DeploySlots);
        Assert.Contains("spawn point set 1 is not on board 'C1_01'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AQuestBattleWithoutDeploySlotsFails()
    {
        var battle = new DatamineLinearHeroBattle(
            "1", "C3_70", 6, 0, 3, new DatamineLinearHeroLoot("upgDmgC001%3/4"), ["necroNpc1Warrior:2"], []);
        var quest = new DatamineLinearHeroEvent(
            "astarCyrus", """{"enemyFaction":"Necrons"}""", ["Ultramarines"], [new DatamineLinearHeroTier(0, [battle])], 6, 7200, 1, 50, new GameCatalogQuestScorePoints(100, 100));

        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineQuestEvents([quest]));

        Assert.Contains("spawnpoints", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void HseTiersWithDifferentTrackersFail()
    {
        var events = Datamine<List<DatamineHomeScreenEvent>>(GameCatalogDenormalizer.DatamineHomeScreenEventsPath);
        var mid = events.FindIndex(hse => hse.EventName == "kill_tyranids_tier_mid");
        var tracker = events[mid].Trackers![0];
        events[mid] = events[mid] with { Trackers = [tracker with { Points = tracker.Points + 1 }, .. events[mid].Trackers!.Skip(1)] };

        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineHseScoring(
            events,
            Datamine<Dictionary<string, List<DatamineTieredProgressReward>>>(GameCatalogDenormalizer.DatamineTieredProgressRewardsPath),
            Datamine<Dictionary<string, DatamineAbility?>>(GameCatalogDenormalizer.DatamineAbilitiesPath)));

        Assert.Contains("'kill_tyranids'", error.Message, StringComparison.Ordinal);
        Assert.Contains("tier 'mid' trackers or modifiers differ", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShippedHseScoringSkipsTheAgainstTheTideLowTierTheGameNoLongerHas()
    {
        var scoring = GameCatalogCompiler.Compile().HseScoring.Single(definition => definition.DefinitionId == "hse-against-the-tide");

        Assert.Equal(["High", "Mid"], scoring.Variants.Single(variant => variant.VariantKey == "default").Tiers.Select(tier => tier.Tier));
        Assert.Equal(["High", "Mid", "Low"], scoring.Variants.Single(variant => variant.VariantKey == "run-2").Tiers.Select(tier => tier.Tier));
    }

    [Fact]
    public void AnUntieredHseRunBesideTieredOnesIsNotServedAsATier()
    {
        // 1.45 ships a holiday Squig Smash (untiered, paying Stikkbombs) under the tiered event's name.
        var events = Datamine<List<DatamineHomeScreenEvent>>(GameCatalogDenormalizer.DatamineHomeScreenEventsPath);
        var tiered = events.First(hse => hse.EventName == "kill_tyranids_tier_mid");
        events.Add(tiered with { EventName = "kill_tyranids" });

        var scoring = ReadShippedHseScoring(events).Single(definition => definition.DefinitionId == "hse-purge-order");

        Assert.DoesNotContain(scoring.Variants.SelectMany(variant => variant.Tiers), tier => tier.Tier == "Default");
    }

    [Fact]
    public void QuestEventsReadTheTokenBankAndScorePoints()
    {
        var quests = GameCatalogCompiler.Compile().QuestEvents;

        Assert.All(quests, quest =>
        {
            Assert.Equal(new GameCatalogQuestTokens(6, 7200, 1, 50), quest.Tokens);
            Assert.Equal(new GameCatalogQuestScorePoints(100, 100), quest.ScorePoints);
        });
    }

    [Fact]
    public void AQuestEventWithoutTokensOrScorePointsFails()
    {
        var battle = new DatamineLinearHeroBattle(
            "1", "C3_70", 6, 4, 3, new DatamineLinearHeroLoot("upgDmgC001%3/4"), ["necroNpc1Warrior:2"], []);
        var quest = new DatamineLinearHeroEvent(
            "astarCyrus", """{"enemyFaction":"Necrons"}""", ["Ultramarines"], [new DatamineLinearHeroTier(0, [battle])], 6, 7200, 1, 50, new GameCatalogQuestScorePoints(100, 100));

        var noBank = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineQuestEvents([quest with { StaminaRegenerationTime = null }]));
        var noScore = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineQuestEvents([quest with { ScorePoints = null }]));

        Assert.Contains("staminaRegenerationTime", noBank.Message, StringComparison.Ordinal);
        Assert.Contains("scorePoints", noScore.Message, StringComparison.Ordinal);
    }
}
