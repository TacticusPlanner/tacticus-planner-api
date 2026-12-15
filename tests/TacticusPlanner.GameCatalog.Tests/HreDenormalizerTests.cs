using System.Text.Json;
using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using TacticusPlanner.GameCatalog.Validation;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class HreDenormalizerTests
{
    private static readonly Lazy<GameCatalogCompilation> Catalog = new(GameCatalogCompiler.Compile);

    private static GameCatalogCompilation Snapshot => Catalog.Value;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static Dictionary<string, JsonElement> Json(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static DatamineHeroReleaseEvent Event(string name = "hero_release_event_1", string? questId = "hre1_q1") =>
        new(
            name,
            "Orks",
            ["PvP"],
            new DatamineHreUnlockableHero("orksWeirdboy", "Rare", "Legendary"),
            new DatamineHreScorePoints(1, 1, 1, 3, 11, [5000], null, [new DatamineHreMilestone(100, "hreCurrency:55")]),
            questId,
            new GameCatalogOhSoCloseOffer(new GameCatalogOhSoCloseOfferPrice(450, 100), new GameCatalogOhSoCloseOfferPrice(100, 100)));

    private static DatamineHreSources Sources(
        DatamineHeroReleaseEvent? hre = null,
        string quests = """{ "hre1": { "quests": [ { "name": "hre1_q1", "rewards": ["hreCurrency:100"], "successorQuests": ["hre1_bonus"], "tasks": [{ "name": "RaidBattles", "target": 5, "locaKey": "RaidBattles_description" }] }, { "name": "hre1_bonus", "rewards": ["summoningToken"], "tasks": [{ "name": "DealDamageWithHero", "target": 15000, "taskParameters": { "heroId": "orksWeirdboy" } }] } ] } }""",
        string chests = """{ "hre_phase_chest_1_00": [{ "rewards": ["hreCurrency:550", "gold:7000-8000", "hreShards:33"] }], "hre_progress_chest_01": [{ "rewards": ["gold:500-550", "hreShards:10-11"] }] }""",
        string products = """{ "p1": { "chestId": "hre_progress_chest_01", "cost": { "type": "hreCurrency", "amount": 100 } }, "p2": { "chestId": "other" } }""") =>
        new(
            [hre ?? Event()],
            Json(quests),
            new DatamineLeaderboards(new Dictionary<string, DatamineLeaderboard>
            {
                ["heroReleaseLeaderboard"] = new(
                    [new DatamineLeaderboardPositionReward(0, "hreCurrency:100")],
                    [new DatamineLeaderboardSchedule(new DatamineLeaderboardOffset(7), [new DatamineLeaderboardTier(0, "hre_phase_chest_1_00")])]),
            }),
            Json(chests),
            Json(products));

    // The game swaps the featured heroes every update, so shipped-data tests check what holds for every event and
    // the reader's rules run on made-up sources below.
    [Fact]
    public void TheShippedEventsAreNumberedFromOneWithTheirLeaderboards()
    {
        var hres = Snapshot.HreViews;

        Assert.NotEmpty(hres);
        Assert.Equal(Enumerable.Range(1, hres.Count).Select(n => $"hero_release_event_{n}"), hres.Select(hre => hre.Id));
        Assert.Equal(
            Enumerable.Range(1, hres.Count).Select(n => n == 1 ? "heroReleaseLeaderboard" : $"heroReleaseLeaderboard_{n}"),
            hres.Select(hre => hre.Leaderboard.Id));
        Assert.All(hres, hre =>
        {
            Assert.False(string.IsNullOrEmpty(hre.HeroId));
            Assert.NotEmpty(hre.Leaderboard.Phases);
            Assert.NotEmpty(hre.Leaderboard.DailyRewards);
        });
    }

    [Fact]
    public void TheShippedMilestonesClimbAndPayCurrency()
    {
        Assert.All(Snapshot.HreViews, hre =>
        {
            Assert.NotEmpty(hre.Milestones);
            Assert.Equal(hre.Milestones.Select(milestone => milestone.ScorePoints).Order(), hre.Milestones.Select(milestone => milestone.ScorePoints));
            Assert.All(hre.Milestones, milestone => Assert.True(milestone.Currency > 0, hre.Id));
        });
    }

    [Fact]
    public void TheShippedMissionsAreIndexedWithOnlyTheLastABonus()
    {
        Assert.All(Snapshot.HreViews.Where(hre => hre.Missions.Count > 0), hre =>
        {
            Assert.Equal(Enumerable.Range(1, hre.Missions.Count), hre.Missions.Select(mission => mission.Index));
            Assert.DoesNotContain(hre.Missions.SkipLast(1), mission => mission.Bonus);
            Assert.All(hre.Missions.SelectMany(mission => mission.Tasks), task => Assert.False(string.IsNullOrEmpty(task.LocaKey)));
        });
    }

    [Fact]
    public void TheShippedChestShopsArePricedInCurrencyWithShardRanges()
    {
        Assert.Contains(Snapshot.HreViews, hre => hre.ChestShop.Count > 0);
        Assert.All(Snapshot.HreViews.SelectMany(hre => hre.ChestShop), chest =>
        {
            Assert.True(chest.Cost > 0, chest.ChestId);
            Assert.InRange(chest.MinShards, 0, chest.MaxShards);
        });
    }

    [Fact]
    public void ASmallEventReadsEveryPart()
    {
        var hre = Assert.Single(GameCatalogDenormalizer.ReadDatamineHres(Sources(), Options));

        Assert.Equal(["hre1_q1", "hre1_bonus"], hre.Missions.Select(mission => mission.Id));
        Assert.Equal((100, false), (hre.Missions[0].Currency, hre.Missions[0].Bonus));
        Assert.Equal(["RaidBattles_description", null], hre.Missions.Select(mission => mission.Tasks[0].LocaKey));
        Assert.Equal(new GameCatalogHrePhaseChest(0, "hre_phase_chest_1_00", 550, 33), hre.Leaderboard.Phases[0].Tiers[0]);
        Assert.Equal([new GameCatalogHreChest("hre_progress_chest_01", 100, 10, 11)], hre.ChestShop);
    }

    [Fact]
    public void AnEventWithQuestGroupsInsteadOfAQuestIdHasNoMissionsYet()
    {
        var hre = Assert.Single(GameCatalogDenormalizer.ReadDatamineHres(
            Sources(Event(questId: null) with { QuestGroups = [new DatamineHreQuestGroupRef("hre_free_chain", "Free")] }),
            Options));

        Assert.Empty(hre.Missions);
    }

    [Fact]
    public void NumberedChestsBelongToTheirOwnEvent()
    {
        var hre = Assert.Single(GameCatalogDenormalizer.ReadDatamineHres(
            Sources(
                chests: """{ "hre_phase_chest_1_00": [{ "rewards": ["hreShards:33"] }], "hre_progress_chest_1_01": [{ "rewards": ["hreShards:11"] }], "hre_progress_chest_1_02": [{ "rewards": ["xpMythic:3"] }], "hre_progress_chest_2_01": [{ "rewards": ["hreShards:5"] }] }""",
                products: """{ "a": { "chestId": "hre_progress_chest_1_01", "cost": { "type": "hreCurrency", "amount": 100 } }, "b": { "chestId": "hre_progress_chest_1_02", "cost": { "type": "hreCurrency", "amount": 1000 } }, "c": { "chestId": "hre_progress_chest_2_01", "cost": { "type": "hreCurrency", "amount": 100 } } }"""),
            Options));

        // A chest with no shards (the last 1.45 chests pay Mythic XP) is served at 0-0.
        Assert.Equal([new GameCatalogHreChest("hre_progress_chest_1_01", 100, 11, 11), new GameCatalogHreChest("hre_progress_chest_1_02", 1000, 0, 0)], hre.ChestShop);
    }

    [Fact]
    public void AnEventWhoseChestsAllCostNothingHasNoShop()
    {
        var hre = Assert.Single(GameCatalogDenormalizer.ReadDatamineHres(
            Sources(
                chests: """{ "hre_phase_chest_1_00": [{ "rewards": ["hreShards:33"] }], "hre_progress_chest_1_01": [{ "rewards": ["hreShards:11"] }] }""",
                products: """{ "a": { "chestId": "hre_progress_chest_1_01", "cost": { "type": "hreCurrency", "amount": 0 } } }"""),
            Options));

        Assert.Empty(hre.ChestShop);
    }

    public static TheoryData<string, DatamineHreSources> InvalidSources() => new()
    {
        { "event name must be hero_release_event_N", Sources(Event(name: "hre")) },
        { "quest group 'hre9' is missing", Sources(Event(questId: "hre9_q1")) },
        { "quest 'hre1_q2' is missing", Sources(quests: """{ "hre1": { "quests": [{ "name": "hre1_q1", "successorQuests": ["hre1_q2"], "tasks": [{ "name": "RaidBattles", "target": 5 }] }] } }""") },
        { "leaderboard 'heroReleaseLeaderboard_2' is missing", Sources(Event(name: "hero_release_event_2")) },
        { "chest 'hre_phase_chest_1_00' is missing", Sources(chests: """{ "hre_progress_chest_01": [{ "rewards": ["hreShards:10-11"] }] }""") },
        { "chest 'hre_progress_chest_1_01' must cost a positive hreCurrency amount", Sources(chests: """{ "hre_phase_chest_1_00": [{ "rewards": ["hreShards:33"] }], "hre_progress_chest_1_01": [{ "rewards": ["hreShards:11"] }], "hre_progress_chest_1_02": [{ "rewards": ["hreShards:12"] }] }""", products: """{ "a": { "chestId": "hre_progress_chest_1_01", "cost": { "type": "hreCurrency", "amount": 0 } }, "b": { "chestId": "hre_progress_chest_1_02", "cost": { "type": "hreCurrency", "amount": 100 } } }""") },
        { "has no hre_progress_chest_1_* chests", Sources(products: """{ "p1": { "chestId": "hre_progress_chest_2_01", "cost": { "type": "hreCurrency", "amount": 100 } } }""") },
        { "must cost a positive hreCurrency amount", Sources(products: """{ "p1": { "chestId": "hre_progress_chest_01", "cost": { "type": "gems", "amount": 100 } } }""") },
        { "reward 'hreShards:x' is not hreShards:N", Sources(chests: """{ "hre_phase_chest_1_00": [{ "rewards": ["hreShards:x"] }], "hre_progress_chest_01": [{ "rewards": ["hreShards:10"] }] }""") },
        { "milestone reward 'gold:5' is not hreCurrency:N", Sources(Event() with { ScorePoints = Event().ScorePoints! with { Rewards = [new DatamineHreMilestone(100, "gold:5")] } }) },
    };

    [Theory]
    [MemberData(nameof(InvalidSources))]
    public void AnUnmappableSourceFailsTheLoad(string expected, DatamineHreSources sources)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.ReadDatamineHres(sources, Options));

        Assert.Contains("'hre'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheShippedEventsResolveTheirReferences()
    {
        var errors = new List<GameCatalogValidationError>();

        GameCatalogValidator.ValidateHres(Snapshot.HreViews, Snapshot.CharacterViews, Snapshot.FactionViews, Snapshot.DamageTypeViews, errors);

        Assert.Empty(errors);
    }

    [Fact]
    public void UnknownReferencesFailValidation()
    {
        var task = new GameCatalogHreMissionTask("SlayEnemiesOfFaction", 1, new Dictionary<string, string> { ["factionId"] = "Squats" }, null);
        var hre = Snapshot.HreViews[0] with
        {
            HeroId = "nobody",
            Missions = [new GameCatalogHreMission(1, "hre1_q1", false, 100, [], [task])],
        };
        var errors = new List<GameCatalogValidationError>();

        GameCatalogValidator.ValidateHres([hre], Snapshot.CharacterViews, Snapshot.FactionViews, Snapshot.DamageTypeViews, errors);

        Assert.All(errors, error => Assert.Equal("InvalidHre", error.Code));
        Assert.Contains(errors, error => error.Message.Contains("unlocks 'nobody'", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Message.Contains("unknown factionId 'Squats'", StringComparison.Ordinal));
    }
}
