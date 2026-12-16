using System.Text.Json;
using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class OffersDenormalizerTests
{
    private static readonly Lazy<GameCatalogCompilation> Compiled = new(GameCatalogCompiler.Compile);
    private static readonly Lazy<IReadOnlyList<GameCatalogOffer>> Shipped = new(() => Compiled.Value.OfferViews);

    // ---- shipped data: invariants -------------------------------------------------------------------

    [Fact]
    public void EveryProductIsServedOnceInCategoryThenIdOrder()
    {
        var offers = Shipped.Value;

        Assert.NotEmpty(offers);
        Assert.Equal(offers.Count, offers.Select(offer => offer.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            offers.OrderBy(offer => offer.Category, StringComparer.Ordinal).ThenBy(offer => offer.Id, StringComparer.Ordinal).Select(offer => offer.Id),
            offers.Select(offer => offer.Id));
    }

    [Fact]
    public void EveryRewardTypeIsPricedOrDeliberatelyUnpriced()
    {
        var unknown = Shipped.Value
            .SelectMany(offer => offer.Rewards)
            .Where(reward => reward.Basis == GameCatalogOfferPriceBasis.Unknown)
            .Select(reward => reward.Type)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        // A new reward type in a datamine bump lands here: add a rule to Data/curated/blackstone-prices.json.
        Assert.True(unknown.Length == 0, $"Reward types with no price rule: {string.Join(", ", unknown)}");
    }

    [Fact]
    public void EveryRewardTypeInsideAChestOrDropTableIsPricedOrDeliberatelyUnpriced()
    {
        var unknown = Compiled.Value.OfferUnknownRewardTypes;

        // A chest or drop table that gains an unruled type lands here: add a rule to Data/curated/blackstone-prices.json.
        Assert.True(unknown.Count == 0, $"Nested reward types with no price rule: {string.Join(", ", unknown)}");
    }

    [Fact]
    public void APriceIsMissingExactlyWhenTheRewardIsUnpriced()
    {
        Assert.All(Shipped.Value.SelectMany(offer => offer.Rewards), reward =>
        {
            Assert.Equal(reward.Basis is GameCatalogOfferPriceBasis.Unpriced or GameCatalogOfferPriceBasis.Unknown, reward.Bs is null);
            Assert.True(reward.Bs is null or >= 0, $"{reward.Type} has a negative price");
            Assert.True(reward.Min <= reward.Max, $"{reward.Type} has min above max");
        });
    }

    [Fact]
    public void AnOffersValueIsTheSumOfItsPricedRewardsAtTheirMidpoint()
    {
        Assert.All(Shipped.Value, offer =>
        {
            var sum = offer.Rewards.Where(reward => reward.Bs is not null).Sum(reward => reward.Bs!.Value * (reward.Min + reward.Max) / 2.0);
            Assert.InRange(offer.ValueBs, sum - 0.01 * (offer.Rewards.Count + 1), sum + 0.01 * (offer.Rewards.Count + 1));
        });
    }

    [Fact]
    public void BonusRewardsAreExpandedOrUnpricedNeverValuedAsThemselves()
    {
        string[] bonuses = ["lhe_bundle_bonus", "battlePassPremium", "battlePassExtraPremium", "battlePassFree"];

        Assert.All(Shipped.Value.SelectMany(offer => offer.Rewards).Where(reward => bonuses.Contains(reward.Type)),
            reward => Assert.Null(reward.Bs));
        Assert.All(Shipped.Value.SelectMany(offer => offer.Rewards).Where(reward => reward.Via is not null),
            reward => Assert.True(bonuses.Contains(reward.Via) || reward.Via!.StartsWith("subscription_", StringComparison.Ordinal),
                $"'{reward.Type}' names an unexpected via '{reward.Via}'"));
    }

    [Fact]
    public void EverySubscriptionIsExpandedIntoItsDailyDeliveriesOverItsDays()
    {
        Assert.DoesNotContain(Shipped.Value.SelectMany(offer => offer.Rewards),
            reward => reward.Type.StartsWith("subscription_", StringComparison.Ordinal));
        var daily = Shipped.Value.SelectMany(offer => offer.Rewards)
            .Where(reward => reward.Via?.StartsWith("subscription_", StringComparison.Ordinal) == true)
            .ToArray();
        Assert.NotEmpty(daily);
        Assert.All(daily, reward =>
        {
            Assert.True(reward.Days > 0);
            Assert.Equal(0, reward.Min % reward.Days!.Value);
        });
        Assert.All(Shipped.Value.SelectMany(offer => offer.Rewards).Where(reward => reward.Days is not null),
            reward => Assert.StartsWith("subscription_", reward.Via));
    }

    [Fact]
    public void EveryHeroReleaseEventWeekOfferNamesItsEventAndWeek()
    {
        var weekOffers = Shipped.Value
            .Where(offer => offer.Category == "HRE Offers" && offer.Id.Contains("_w", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(weekOffers);
        Assert.All(weekOffers.Where(offer => offer.EventKind is not null), offer =>
        {
            Assert.Equal(GameCatalogOfferEventKinds.HeroReleaseEvent, offer.EventKind);
            Assert.NotNull(offer.EventNumber);
            Assert.NotNull(offer.EventWeek);
        });
        Assert.Contains(weekOffers, offer => offer.EventKind == GameCatalogOfferEventKinds.HeroReleaseEvent);
    }

    [Fact]
    public void OnlyHeroReleaseEventOffersHaveAWeek() =>
        Assert.All(Shipped.Value.Where(offer => offer.EventWeek is not null),
            offer => Assert.Equal(GameCatalogOfferEventKinds.HeroReleaseEvent, offer.EventKind));

    [Fact]
    public void EveryQuestBundleWithAQuestPaysItsHerosShardsPerMedal()
    {
        var bundles = Shipped.Value.Where(offer => offer.EventKind == GameCatalogOfferEventKinds.QuestEvent).ToArray();

        Assert.NotEmpty(bundles);
        Assert.Contains(bundles, bundle => bundle.Rewards.Any(reward => reward.Via == "lhe_bundle_bonus"));
        Assert.All(bundles.SelectMany(bundle => bundle.Rewards).Where(reward => reward.Via == "lhe_bundle_bonus"), reward =>
        {
            Assert.StartsWith("shards_", reward.Type, StringComparison.Ordinal);
            Assert.Equal(0, reward.Min % 3);
        });
    }

    // ---- made-up inputs: rules ----------------------------------------------------------------------

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static GameCatalogBlackstonePriceRule Rule(string pattern, double? bs, string basis = GameCatalogOfferPriceBasis.Market, string? per = null) =>
        new(pattern, bs, basis, per, null);

    private static readonly GameCatalogBlackstonePriceRule[] DefaultRules =
    [
        Rule("gems", 1),
        Rule("first_a", 2),
        Rule("first_.+", 1),
        Rule("hero_(?<unit>.+)", 10, GameCatalogOfferPriceBasis.Projected, "unlockShard"),
        Rule("stamina_.+", null, GameCatalogOfferPriceBasis.Unpriced),
        Rule("lhe_bundle_bonus|battlePassPremium|battlePassExtraPremium", null, GameCatalogOfferPriceBasis.Unpriced),
        Rule("shards_.+", 35),
    ];

    private static Dictionary<string, JsonElement> Products(params (string Id, string Category, string[] Rewards)[] products) =>
        products.ToDictionary(
            product => product.Id,
            product => Json(JsonSerializer.Serialize(new { category = product.Category, price = 1999, rewards = product.Rewards })),
            StringComparer.Ordinal);

    private static IReadOnlyList<GameCatalogOffer> Build(
        Dictionary<string, JsonElement> products,
        GameCatalogBlackstonePriceRule[]? rules = null,
        string chests = "{}",
        string dropTables = "{}",
        IReadOnlyList<DatamineLinearHeroEvent>? quests = null,
        string battlePasses = "[]",
        Dictionary<string, List<DatamineTieredProgressReward>>? tracks = null) =>
        Build(products, out _, rules, chests, dropTables, quests, battlePasses, tracks);

    private static IReadOnlyList<GameCatalogOffer> Build(
        Dictionary<string, JsonElement> products,
        out IReadOnlyList<string> unknownTypes,
        GameCatalogBlackstonePriceRule[]? rules = null,
        string chests = "{}",
        string dropTables = "{}",
        IReadOnlyList<DatamineLinearHeroEvent>? quests = null,
        string battlePasses = "[]",
        Dictionary<string, List<DatamineTieredProgressReward>>? tracks = null) =>
        GameCatalogDenormalizer.BuildOffers(new DatamineOfferSources(
            products,
            new GameCatalogBlackstonePrices(rules ?? DefaultRules),
            Json(chests).EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
            Json(dropTables).EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["spaceMarine"] = "Rare" },
            [new GameCatalogUnlockShardCost("Common", 40), new GameCatalogUnlockShardCost("Rare", 130)],
            quests ?? [],
            [.. Json(battlePasses).EnumerateArray().Select(pass => pass.Clone())],
            tracks ?? []),
            out unknownTypes);

    private static GameCatalogOffer Single(params string[] rewards) =>
        Assert.Single(Build(Products(("offer", "Bundles", rewards))));

    [Fact]
    public void TheFirstMatchingRuleWins()
    {
        var offer = Single("first_a:1", "first_b:1");

        Assert.Equal([2.0, 1.0], offer.Rewards.Select(reward => reward.Bs!.Value));
        Assert.Equal(3, offer.ValueBs);
    }

    [Fact]
    public void ARuleMatchesTheWholeTypeOnly()
    {
        var reward = Assert.Single(Single("gemsPack:1").Rewards);

        Assert.Null(reward.Bs);
        Assert.Equal(GameCatalogOfferPriceBasis.Unknown, reward.Basis);
    }

    [Fact]
    public void ARangeIsValuedAtItsMidpoint()
    {
        var offer = Single("gems:10-20");

        Assert.Equal((10, 20), (offer.Rewards[0].Min, offer.Rewards[0].Max));
        Assert.Equal(15, offer.ValueBs);
    }

    [Fact]
    public void AnUnlockShardRulePaysTheUnitsUnlockShardsAtItsBaseRarity()
    {
        var offer = Single("hero_spaceMarine:1", "hero_nobody:1");

        Assert.Equal(1300, offer.Rewards[0].Bs);
        Assert.Equal(GameCatalogOfferPriceBasis.Projected, offer.Rewards[0].Basis);
        Assert.Null(offer.Rewards[1].Bs);
        Assert.Equal(GameCatalogOfferPriceBasis.Unknown, offer.Rewards[1].Basis);
    }

    [Fact]
    public void AnUnpricedRuleAddsNothingToTheValue()
    {
        var offer = Single("stamina_lhe:5", "gems:10");

        Assert.Equal(GameCatalogOfferPriceBasis.Unpriced, offer.Rewards[0].Basis);
        Assert.Equal(10, offer.ValueBs);
    }

    [Fact]
    public void AZeroAmountRewardIsLeftOut() =>
        Assert.Equal(["gems"], Single("gems:10", "abilityTokenCommon_Imperial:0").Rewards.Select(reward => reward.Type));

    [Fact]
    public void AnUnparseableRewardFailsTheBuild() =>
        Assert.Throws<InvalidOperationException>(() => Single("gems:ten"));

    [Fact]
    public void ASubscriptionPaysItsDailyDeliveryEveryDayItRuns()
    {
        var subscriptions = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["subscription_gems001"] = Json("""{ "duration": "30", "rewards": ["gems:60", "stamina_waves:1"] }"""),
        };
        var offer = Assert.Single(GameCatalogDenormalizer.BuildOffers(new DatamineOfferSources(
            Products(("offer", "Blackstone Subscription", ["gems:200", "subscription_gems001:1", "subscription_unknown:1"])),
            new GameCatalogBlackstonePrices([.. DefaultRules, Rule("subscription_.+", null, GameCatalogOfferPriceBasis.Unpriced)]),
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal),
            [],
            [],
            [],
            new Dictionary<string, List<DatamineTieredProgressReward>>(StringComparer.Ordinal),
            Subscriptions: subscriptions)));

        Assert.Equal(
            [("gems", 200, (int?)null, (string?)null), ("gems", 1800, 30, "subscription_gems001"),
                ("stamina_waves", 30, 30, "subscription_gems001"), ("subscription_unknown", 1, null, null)],
            offer.Rewards.Select(reward => (reward.Type, reward.Min, reward.Days, reward.Via)));
        Assert.Equal(2000, offer.ValueBs);
    }

    [Fact]
    public void ASubscriptionWithoutADurationFailsTheBuild()
    {
        var subscriptions = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["subscription_x"] = Json("""{ "rewards": ["gems:60"] }"""),
        };
        Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.BuildOffers(new DatamineOfferSources(
            Products(("offer", "Bundles", ["subscription_x:1"])),
            new GameCatalogBlackstonePrices(DefaultRules),
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal),
            [],
            [],
            [],
            new Dictionary<string, List<DatamineTieredProgressReward>>(StringComparer.Ordinal),
            Subscriptions: subscriptions)));
    }

    // ---- made-up inputs: chests and drop tables -----------------------------------------------------

    [Fact]
    public void AChestIsWorthTheAverageOfItsVariants()
    {
        var offers = Build(
            Products(("offer", "Bundles", ["chest_a:2"])),
            chests: """{ "chest_a": [ { "rewards": ["gems:10", "gems:20"] }, { "rewards": ["gems:30"] } ] }""");

        var reward = Assert.Single(Assert.Single(offers).Rewards);
        Assert.Equal(30, reward.Bs);
        Assert.Equal(GameCatalogOfferPriceBasis.Chest, reward.Basis);
        Assert.Equal(60, offers[0].ValueBs);
    }

    [Fact]
    public void AChestThatHoldsItselfCountsThatBranchAsNothing()
    {
        var offers = Build(
            Products(("offer", "Bundles", ["loop:1"])),
            chests: """{ "loop": [ { "rewards": ["loop:1", "gems:5"] } ] }""");

        Assert.Equal(5, Assert.Single(Assert.Single(offers).Rewards).Bs);
    }

    [Theory]
    [InlineData("randomRoll", 15)]
    [InlineData("urnOfBalls", 15)]
    [InlineData("dropAll", 40)]
    [InlineData("draft", 30)]
    public void ADropTableIsWorthWhatItsKindPays(string kind, double bs)
    {
        var offers = Build(
            Products(("offer", "Bundles", ["table:1"])),
            dropTables: $$"""
                {
                  "table": {
                    "type": "{{kind}}",
                    "rewards": [
                      { "reward": "gems", "amountMin": 10, "amountMax": 10, "weight": 3 },
                      { "reward": "gems", "amountMin": 20, "amountMax": 40, "weight": 1 }
                    ]
                  }
                }
                """);

        var reward = Assert.Single(Assert.Single(offers).Rewards);
        Assert.Equal(bs, reward.Bs);
        Assert.Equal(GameCatalogOfferPriceBasis.DropTable, reward.Basis);
    }

    [Fact]
    public void ARuleWinsOverAChestOfTheSameName()
    {
        var offers = Build(
            Products(("offer", "Bundles", ["gems:1"])),
            chests: """{ "gems": [ { "rewards": ["shards_x:100"] } ] }""");

        Assert.Equal(GameCatalogOfferPriceBasis.Market, Assert.Single(Assert.Single(offers).Rewards).Basis);
    }

    [Fact]
    public void ADropTableOfOnlyUnpricedEntriesIsUnpricedNotFree()
    {
        var offers = Build(
            Products(("offer", "Bundles", ["draft_points:100"])),
            dropTables: """
                {
                  "draft_points": {
                    "type": "draft",
                    "rewards": [ { "reward": "stamina_a", "amountMin": 5 }, { "reward": "stamina_b", "amountMin": 10 } ]
                  }
                }
                """);

        var reward = Assert.Single(Assert.Single(offers).Rewards);
        Assert.Equal((null, GameCatalogOfferPriceBasis.Unpriced), (reward.Bs, reward.Basis));
        Assert.Equal(0, offers[0].ValueBs);
    }

    [Fact]
    public void ADropTableRewardCarriesTheGamesIconForIt()
    {
        var offers = Build(
            Products(("offer", "Bundles", ["upgradesMythic:2", "plainTable:1", "gems:10"])),
            dropTables: """
                {
                  "upgradesMythic": { "type": "randomRoll", "icon": "ui_icon_droptable_upgrade_mythic", "rewards": [ { "reward": "gems", "amountMin": 5 } ] },
                  "plainTable": { "type": "randomRoll", "rewards": [ { "reward": "gems", "amountMin": 5 } ] }
                }
                """);

        Assert.Equal(
            ["ui_icon_droptable_upgrade_mythic", null, null],
            Assert.Single(offers).Rewards.Select(reward => reward.Icon));
    }

    [Fact]
    public void AChestOfOnlyUnpricedRewardsIsUnpricedNotFree()
    {
        var offers = Build(
            Products(("offer", "Bundles", ["chest_a:1"])),
            chests: """{ "chest_a": [ { "rewards": ["stamina_a:5"] }, { "rewards": [] } ] }""");

        var reward = Assert.Single(Assert.Single(offers).Rewards);
        Assert.Equal((null, GameCatalogOfferPriceBasis.Unpriced), (reward.Bs, reward.Basis));
    }

    [Fact]
    public void AnUnruledTypeInsideAChestOrDropTableIsListed()
    {
        var offers = Build(
            Products(("offer", "Bundles", ["chest_a:1", "table:1"])),
            out var unknown,
            chests: """{ "chest_a": [ { "rewards": ["gems:10", "mystery_chest:1"] } ] }""",
            dropTables: """{ "table": { "type": "randomRoll", "rewards": [ { "reward": "gems" }, { "reward": "mystery_table" } ] } }""");

        // The containers keep the price of what is priced; the unruled types are reported.
        Assert.Equal([10.0, 0.5], Assert.Single(offers).Rewards.Select(reward => reward.Bs!.Value));
        Assert.Equal(["mystery_chest", "mystery_table"], unknown);
    }

    // ---- made-up inputs: events and bonus expansion -------------------------------------------------

    private static DatamineLinearHeroEvent Quest(int number, int battles) =>
        new(
            "orksWeirdboy",
            "{}",
            [],
            [new DatamineLinearHeroTier(0, [.. Enumerable.Range(1, battles).Select(battle =>
                new DatamineLinearHeroBattle($"{battle}", "board", 0, 4, 0, new DatamineLinearHeroLoot(null), [], []))])],
            TrackingEventNumber: number,
            OfferBundleBonus: new DatamineLinearHeroBundleBonus(["shards_orksWeirdboy:2"]));

    [Fact]
    public void AQuestBundlesBonusPaysShardsPerMedalOfEveryBattle()
    {
        var offer = Assert.Single(Build(
            Products(("realMoneyProduct_lhe_adventure_bundle_91", "Quest Bundles", ["gems:10", "lhe_bundle_bonus:1"])),
            quests: [Quest(91, 17)]));

        Assert.Equal((GameCatalogOfferEventKinds.QuestEvent, 91), (offer.EventKind, offer.EventNumber));
        var shards = offer.Rewards[1];
        Assert.Equal(("shards_orksWeirdboy", 102, 102, "lhe_bundle_bonus"), (shards.Type, shards.Min, shards.Max, shards.Via));
        Assert.Equal(10 + (102 * 35), offer.ValueBs);
    }

    [Fact]
    public void AQuestBundleWithNoQuestKeepsItsBonusUnpriced()
    {
        var offer = Assert.Single(Build(
            Products(("realMoneyProduct_lhe_adventure_bundle_90", "Quest Bundles", ["lhe_bundle_bonus:1"])),
            quests: [Quest(91, 17)]));

        var bonus = Assert.Single(offer.Rewards);
        Assert.Equal(("lhe_bundle_bonus", GameCatalogOfferPriceBasis.Unpriced), (bonus.Type, bonus.Basis));
    }

    [Fact]
    public void AQuestWithNoBundleBonusKeepsTheBonusRewardListed()
    {
        var offer = Assert.Single(Build(
            Products(("realMoneyProduct_lhe_adventure_bundle_91", "Quest Bundles", ["gems:10", "lhe_bundle_bonus:1"])),
            quests: [Quest(91, 17) with { OfferBundleBonus = new DatamineLinearHeroBundleBonus([]) }]));

        var bonus = offer.Rewards[1];
        Assert.Equal(("lhe_bundle_bonus", GameCatalogOfferPriceBasis.Unpriced, (string?)null), (bonus.Type, bonus.Basis, bonus.Via));
        Assert.Equal(10, offer.ValueBs);
    }

    [Fact]
    public void ABattlePassTrackWithNoChestsKeepsThePremiumRewardListed()
    {
        var offer = Assert.Single(Build(
            Products(("product_bp_44", "Battle Pass", ["battlePassPremium:1"])),
            battlePasses: """[ { "trackingEventNumber": 44, "progressRewardDetails": [ { "progressRewardId": "bp_44_premium" } ] } ]""",
            tracks: new Dictionary<string, List<DatamineTieredProgressReward>>(StringComparer.Ordinal)
            {
                ["bp_44_premium"] = [new(1, "", null, null), new(2, "", null, null)],
            }));

        var premium = Assert.Single(offer.Rewards);
        Assert.Equal(("battlePassPremium", GameCatalogOfferPriceBasis.Unpriced), (premium.Type, premium.Basis));
    }

    [Fact]
    public void ABattlePassPremiumPaysItsTracksSummedRewards()
    {
        var offers = Build(
            Products(("product_bp_44", "Battle Pass", ["battlePassPremium:1", "battlePassExtraPremium:1"])),
            battlePasses: """
                [
                  { "trackingEventNumber": 43, "progressRewardDetails": [ { "progressRewardId": "bp_43_premium" } ] },
                  {
                    "trackingEventNumber": 44,
                    "progressRewardDetails": [
                      { "progressRewardId": "bp_44_free" },
                      { "progressRewardId": "bp_44_premium" },
                      { "progressRewardId": "bp_44_extra_premium" }
                    ]
                  }
                ]
                """,
            tracks: new Dictionary<string, List<DatamineTieredProgressReward>>(StringComparer.Ordinal)
            {
                ["bp_44_premium"] = [new(1, "gems:10", null, null), new(2, "", null, null), new(3, "gems:5-15", null, null), new(4, "shards_x:2", null, null)],
                ["bp_44_extra_premium"] = [new(1, "gems:100", null, null)],
                ["bp_44_free"] = [new(1, "gems:3", null, null)],
                ["bp_43_premium"] = [new(1, "gems:999", null, null)],
            });
        var offer = Assert.Single(offers, offer => offer.Id == "product_bp_44");

        Assert.Equal((GameCatalogOfferEventKinds.BattlePass, 44), (offer.EventKind, offer.EventNumber));
        Assert.Null(offer.Cost);
        Assert.Equal(
            [("gems", 15, 25, "battlePassPremium"), ("shards_x", 2, 2, "battlePassPremium"), ("gems", 100, 100, "battlePassExtraPremium")],
            offer.Rewards.Select(reward => (reward.Type, reward.Min, reward.Max, reward.Via)));
        Assert.Equal(20 + 70 + 100, offer.ValueBs);
    }

    [Fact]
    public void ABattlePassNamingAMissingTrackFailsTheBuild() =>
        Assert.Throws<InvalidOperationException>(() => Build(
            Products(("product_bp_44", "Battle Pass", ["battlePassPremium:1"])),
            battlePasses: """[ { "trackingEventNumber": 44, "progressRewardDetails": [ { "progressRewardId": "bp_44_premium" } ] } ]"""));

    [Theory]
    [InlineData("realMoneyProduct_hreBundle_w2_47_SHD", "HRE Offers", GameCatalogOfferEventKinds.HeroReleaseEvent, 47, 2)]
    [InlineData("realMoneyProduct_hreEventWeeklyPass_w1_46", "HRE Offers", GameCatalogOfferEventKinds.HeroReleaseEvent, 46, 1)]
    [InlineData("realMoneyProduct_bundle_w2_47", "Bundles", null, null, null)]
    [InlineData("realMoneyProduct_lhe_adventure_bundle_91", "Quest Bundles", GameCatalogOfferEventKinds.QuestEvent, 91, null)]
    [InlineData("product_bp_44_ep_upgrade", "Battle Pass", GameCatalogOfferEventKinds.BattlePass, 44, null)]
    [InlineData("realMoneyProduct_gems_004", "Blackstone", null, null, null)]
    public void TheEventComesFromTheProductId(string id, string category, string? kind, int? number, int? week)
    {
        var offer = Assert.Single(Build(Products((id, category, ["gems:1"]))));

        Assert.Equal((kind, number, week), (offer.EventKind, offer.EventNumber, offer.EventWeek));
    }

    [Fact]
    public void ABattlePassWithAFreeTrackServesItAsAFreeOfferNextToItsPremiumOffers()
    {
        var offers = Build(
            Products(("product_bp_44", "Battle Pass", ["battlePassPremium:1"])),
            battlePasses: """
                [
                  { "trackingEventNumber": 43, "progressRewardDetails": [ { "progressRewardId": "bp_43_free" } ] },
                  {
                    "trackingEventNumber": 44,
                    "progressRewardDetails": [ { "progressRewardId": "bp_44_free" }, { "progressRewardId": "bp_44_premium" } ]
                  }
                ]
                """,
            tracks: new Dictionary<string, List<DatamineTieredProgressReward>>(StringComparer.Ordinal)
            {
                ["bp_44_premium"] = [new(1, "gems:10", null, null)],
                ["bp_44_free"] = [new(1, "gems:3", null, null), new(2, "gems:4", null, null)],
                ["bp_43_free"] = [new(1, "gems:999", null, null)],
            });

        // Pass 43 has no premium offer on sale, so its free track is not served either.
        Assert.Equal(["product_bp_44", "product_bp_44_free"], offers.Select(offer => offer.Id));
        var free = offers[1];
        Assert.Equal(("Battle Pass", 0, GameCatalogOfferEventKinds.BattlePass, 44), (free.Category, free.PriceUsdCents, free.EventKind, free.EventNumber));
        Assert.Equal(new GameCatalogOfferCost(GameCatalogOfferCost.Free, 0, 0), free.Cost);
        Assert.Equal([("gems", 7, 7, "battlePassFree")], free.Rewards.Select(reward => (reward.Type, reward.Min, reward.Max, reward.Via)));
        Assert.Equal(7, free.ValueBs);
    }

    private static Dictionary<string, JsonElement> ShopProducts(string json) =>
        Json(json).EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal);

    private static IReadOnlyList<GameCatalogOffer> BuildShop(string shopProducts, string chests = "{}", IReadOnlyDictionary<int, int>? hreEventNumbers = null) =>
        GameCatalogDenormalizer.BuildOffers(new DatamineOfferSources(
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            new GameCatalogBlackstonePrices([.. DefaultRules, Rule("seasonalEventCurrencyJune2026", 20, GameCatalogOfferPriceBasis.Currency)]),
            Json(chests).EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal),
            [],
            [],
            [],
            new Dictionary<string, List<DatamineTieredProgressReward>>(StringComparer.Ordinal),
            ShopProducts(shopProducts),
            hreEventNumbers));

    [Fact]
    public void AShopProductCostsItsCurrencyPricedInBlackstone()
    {
        var offer = Assert.Single(BuildShop("""
            { "product_daily_resources_s_gems": { "productType": "product", "rewards": ["gems:30", "unpriced_thing"], "cost": { "type": "gems", "amount": 125 } } }
            """));

        Assert.Equal(("Blackstone Shop", 0, 30.0), (offer.Category, offer.PriceUsdCents, offer.ValueBs));
        Assert.Equal(new GameCatalogOfferCost("gems", 125, 125), offer.Cost);
        // A reward with no amount pays one.
        Assert.Equal([("gems", 30), ("unpriced_thing", 1)], offer.Rewards.Select(reward => (reward.Type, reward.Min)));
    }

    [Fact]
    public void AChestProductPaysItsOnlyVariantsRewardsOrStaysAChest()
    {
        var offers = BuildShop(
            """
            {
              "product_se_progress_chest_june_2026_week1_1": { "productType": "chest", "chestId": "one", "cost": { "type": "seasonalEventCurrencyJune2026", "amount": 10 } },
              "product_chest_wood": { "productType": "chest", "chestId": "many", "cost": { "type": "gems", "amount": 330 } }
            }
            """,
            chests: """
                {
                  "one": [ { "rewards": ["gems:50", "gems:20"] } ],
                  "many": [ { "rewards": ["gems:10"] }, { "rewards": ["gems:30"] } ]
                }
                """);

        var wood = Assert.Single(offers, offer => offer.Id == "product_chest_wood");
        Assert.Equal(("Blackstone Chests", "many", 20.0), (wood.Category, Assert.Single(wood.Rewards).Type, wood.ValueBs));
        var june = Assert.Single(offers, offer => offer.Id != "product_chest_wood");
        Assert.Equal("Seasonal Event Chests", june.Category);
        Assert.Equal(["gems", "gems"], june.Rewards.Select(reward => reward.Type));
        Assert.Equal(new GameCatalogOfferCost("seasonalEventCurrencyJune2026", 10, 200), june.Cost);
    }

    [Fact]
    public void FreeProductsAreFreeGiftsAndProductsWithNoRewardAreLeftOut()
    {
        var offers = BuildShop("""
            {
              "product_webstore_free_may_2026": { "productType": "product", "rewards": ["gems:50"], "cost": { "type": "gems", "amount": 0 } },
              "product_empty_free": { "productType": "product", "cost": { "type": "gems", "amount": 0 } },
              "product_calendar_blackstone_week_day_1_S4_LD": { "productType": "product", "rewards": ["gems:5"], "cost": { "type": "gems", "amount": 399 } }
            }
            """);

        Assert.Equal(
            [("Blackstone Week", "product_calendar_blackstone_week_day_1_S4_LD"), ("Free Gifts", "product_webstore_free_may_2026")],
            offers.Select(offer => (offer.Category, offer.Id)));
        Assert.Equal(new GameCatalogOfferCost("gems", 0, 0), offers[1].Cost);
    }

    [Fact]
    public void AnHreCrateBelongsToItsEventsNumber()
    {
        var offer = Assert.Single(BuildShop(
            """
            { "product_hre_progress_chest_2_05": { "productType": "product", "rewards": ["gems:1"], "cost": { "type": "hreCurrency", "amount": 300 } } }
            """,
            hreEventNumbers: new Dictionary<int, int> { [2] = 46 }));

        Assert.Equal(("HRE Crates", GameCatalogOfferEventKinds.HeroReleaseEvent, 46), (offer.Category, offer.EventKind, offer.EventNumber));
        // hreCurrency has no rule here, so the cost has no Blackstone value.
        Assert.Null(offer.Cost!.Bs);
    }

    [Fact]
    public void EveryShippedShopOfferHasACostAndEveryRealMoneyOfferNone() =>
        Assert.All(Shipped.Value, offer =>
            Assert.Equal(offer.PriceUsdCents == 0, offer.Cost is not null));
}
