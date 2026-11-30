using TacticusPlanner.Api.Features.PlayerData;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;
using TacticusPlanner.GameDomain;
using TacticusPlanner.TacticusApi.Models.Player;

namespace TacticusPlanner.Api.Tests;

/// <summary>
/// Exercises <see cref="PlayerDataTransformer"/> directly against a real (embedded) catalog snapshot,
/// without any HTTP host or database — the transformer's only dependency is <see cref="IGameCatalogProvider"/>.
/// </summary>
public sealed class PlayerDataTransformerTests
{
    private sealed class TestCatalogProvider : IGameCatalogProvider
    {
        public GameCatalogSnapshot Current { get; } = GameCatalogLoader.Load();
    }

    /// <summary>Real catalog MoW id (Ultramarines, see units/units-ultramarines.json).</summary>
    private const string MowUnitId = "ultraDreadnought";

    private static PlayerDataTransformer CreateTransformer() => new(new TestCatalogProvider());

    private static PlayerResponse BuildResponse(string configHash = "hash-1") =>
        BuildResponse(configHash, DefaultCampaigns());

    private static List<CampaignProgress> DefaultCampaigns() =>
    [
        new CampaignProgress
        {
            Id = "campaign1", // real catalog groupId (see GameCatalogDatasets)
            Name = "Indomitus",
            Type = "Standard",
            Battles =
            [
                // BattleIndex 0 has never been attempted (AttemptsUsed 0) — excluded from
                // LiveProgress.BattleAttempts, but still counts toward the high-water mark.
                new CampaignLevel { BattleIndex = 0, AttemptsLeft = 3, AttemptsUsed = 0 },
                new CampaignLevel { BattleIndex = 2, AttemptsLeft = 2, AttemptsUsed = 1 },
            ],
        },
        new CampaignProgress
        {
            Id = "eventCampaign1",
            Name = string.Empty,
            Type = "Standard",
            Battles =
            [
                new CampaignLevel { BattleIndex = 14, AttemptsLeft = 9, AttemptsUsed = 1 },
                new CampaignLevel { BattleIndex = 5, AttemptsLeft = 9, AttemptsUsed = 1 },
                new CampaignLevel { BattleIndex = 3, AttemptsLeft = 9, AttemptsUsed = 1 },
            ],
        },
    ];

    private static PlayerResponse BuildResponse(string configHash, List<CampaignProgress> campaigns) => new()
    {
        Player = new Player
        {
            Details = new PlayerDetails { Name = "Tester", PowerLevel = 100 },
            Units =
            [
                new Unit
                {
                    Id = "ultraTigurius", // real catalog character id
                    Name = "Tigurius",
                    ProgressionIndex = 11,
                    Xp = 200000,
                    XpLevel = 35,
                    Rank = 12,
                    Shards = 59,
                    MythicShards = 0,
                    Abilities = [new Ability { Id = "StormOfWrath", Level = 35 }],
                    Upgrades = [0, 2, 4],
                    Items = [new Equipment { SlotId = "Slot3", Id = "I_Booster_Crit_E001", Name = "Crit Booster", Rarity = "Epic", Level = 1 }],
                },
                new Unit
                {
                    Id = MowUnitId, // real catalog MoW id — no rank/equipment on the mapped record
                    Name = "Dreadnought",
                    ProgressionIndex = 5,
                    Xp = 1000,
                    XpLevel = 10,
                    Rank = 0,
                    Shards = 3,
                    MythicShards = 0,
                    Abilities = [],
                    Upgrades = [],
                    Items = [],
                },
            ],
            Inventory = new Inventory
            {
                Upgrades = [new Upgrade { Id = "upgHpC004", Name = "Health Common", Amount = 3 }],
                Shards =
                [
                    new Shard { Id = "ultraTigurius", Amount = 100 },
                    new Shard { Id = "necroWarden", Amount = 40 },
                ],
                MythicShards = [new Shard { Id = "ultraTigurius", Amount = 5 }],
                XpBooks = [],
                AbilityBadges = new AbilityBadges { Imperial = [], Xenos = [], Chaos = [] },
                Components =
                [
                    new MoWComponent { Name = "Plasma Core", GrandAlliance = "Imperial", Amount = 4 },
                    new MoWComponent { Name = "Void Shield", GrandAlliance = "Imperial", Amount = 6 },
                    new MoWComponent { Name = "Warp Fragment", GrandAlliance = "Chaos", Amount = 2 },
                ],
                ForgeBadges = [],
                Orbs = new Orbs { Imperial = [], Xenos = [], Chaos = [] },
                Items = [new InventoryEquipment { Id = "I_Booster_Crit_E001", Name = "Crit Booster", Level = 1, Amount = 2 }],
                RequisitionOrders = new RequisitionOrders { Regular = 69, Blessed = 11 },
                ResetStones = 2,
            },
            Progress = new Progress
            {
                Campaigns = campaigns,
                LegendaryEvents =
                [
                    new LegendaryEvent
                    {
                        Id = "emperLucius",
                        CurrentPoints = 100,
                        CurrentCurrency = 5,
                        CurrentShards = 2,
                        CurrentClaimedChestIndex = 1,
                        Lanes =
                        [
                            new LegendaryEventLane
                            {
                                Id = 1,
                                Name = "Alpha",
                                Progress =
                                [
                                    new LegendaryEventProgress { ObjectivesCleared = [0, 1], HighScore = 25, EncounterPoints = 25 },
                                ],
                            },
                            new LegendaryEventLane
                            {
                                Id = 3,
                                Name = "Gamma",
                                Progress = [],
                            },
                        ],
                    },
                ],
            },
        },
        Metadata = new Metadata { ConfigHash = configHash, LastUpdatedOn = 1_780_000_000, Scopes = ["Player"] },
    };

    [Fact]
    public void SplitsUnitsIntoCharactersAndMowsByRealCatalogId()
    {
        var result = CreateTransformer().Transform(BuildResponse());

        var character = Assert.Single(result.Characters);
        Assert.Equal("ultraTigurius", character.UnitId.Value);
        Assert.Equal(UnitRank.Gold1, character.Rank);
        Assert.Equal(UnitProgression.EpicRedThreeStars, character.ProgressionIndex);
        Assert.Single(character.Abilities);
        Assert.Equal("StormOfWrath", character.Abilities[0].AbilityId);
        Assert.Equal([0, 2, 4], character.AppliedUpgradeSlots);
        var equipped = Assert.Single(character.EquippedItems);
        Assert.Equal("I_Booster_Crit_E001", equipped.EquipmentId);

        var mow = Assert.Single(result.Mows);
        Assert.Equal(MowUnitId, mow.UnitId.Value);
        // PlayerMowRecord has no Rank/EquippedItems properties at all — enforced at compile time, not
        // just by a runtime assertion (MoWs don't have ranks or equipment slots).
    }

    [Fact]
    public void SplitsInventoryUpgradesAndItemsIntoTheirOwnChunksAndKeepsRequisitionOrdersInInventory()
    {
        var result = CreateTransformer().Transform(BuildResponse());

        var upgrade = Assert.Single(result.InventoryUpgrades);
        Assert.Equal("upgHpC004", upgrade.UpgradeId);

        var item = Assert.Single(result.InventoryItems);
        Assert.Equal("I_Booster_Crit_E001", item.ItemId);

        Assert.Equal(69, result.Inventory.RequisitionOrdersRegular);
        Assert.Equal(11, result.Inventory.RequisitionOrdersBlessed);
        Assert.Equal(2, result.Inventory.ResetStones);
    }

    [Fact]
    public void MergesRegularAndMythicShardsButExcludesAlreadyUnlockedUnits()
    {
        var result = CreateTransformer().Transform(BuildResponse());

        // ultraTigurius has both a regular and a mythic shard entry in the raw response, but it's
        // already unlocked (present in result.Characters) — its shard counts live on that character
        // record instead (PlayerBaseUnitRecord.Shards/MythicShards), so it must not also appear here.
        Assert.DoesNotContain(result.InventoryShards, shard => shard.UnitId == "ultraTigurius");

        // necroWarden has no matching entry in Units at all — not yet unlocked — so its shard progress
        // is kept, merging the regular-only entry with a defaulted MythicAmount.
        var necroWarden = Assert.Single(result.InventoryShards);
        Assert.Equal("necroWarden", necroWarden.UnitId.Value);
        Assert.Equal(40, necroWarden.Amount);
        Assert.Equal(0, necroWarden.MythicAmount);
    }

    [Fact]
    public void SumsMowComponentsPerGrandAllianceInsteadOfKeepingPerItemRows()
    {
        var result = CreateTransformer().Transform(BuildResponse());

        Assert.Equal(10, result.Inventory.Components.Imperial.Amount); // 4 + 6
        Assert.Equal(0, result.Inventory.Components.Xenos.Amount);
        Assert.Equal(2, result.Inventory.Components.Chaos.Amount);
    }

    [Fact]
    public void SplitsCampaignProgressByEventIdAndSimplifiesToIdentityPlusHighWaterMark()
    {
        var result = CreateTransformer().Transform(BuildResponse());

        var standard = Assert.Single(result.CampaignProgress);
        Assert.Equal("campaign1", standard.TacticusCampaignId.Value);
        Assert.Equal("Standard", standard.Type);
        Assert.Equal(2, standard.HighestCompletedBattleIndex);

        var evt = Assert.Single(result.CampaignEventsProgress);
        Assert.Equal("eventCampaign1", evt.TacticusCampaignId.Value);
        Assert.Equal(1, evt.CompletedBattleCount);
        Assert.Equal(["AMSC3B", "AMSC13B"], evt.CompletedChallengeBattlesIds);
    }

    [Fact]
    public void CatalogCampaignEventBattleIndicesMatchTheUpstreamPerTrackIndices()
    {
        var battles = new TestCatalogProvider().Current.CampaignBattlesByGroup["eventCampaign1"];
        var standard = battles.Where(battle => battle.Type == "Standard").ToArray();

        Assert.Equal(3, standard.Single(battle => battle.Id == "AMSC3B").BattleIndex);
        Assert.Equal(14, standard.Single(battle => battle.Id == "AMSC13B").BattleIndex);
        Assert.Equal(0, battles.First(battle => battle.Type == "Extremis").BattleIndex);
    }

    [Fact]
    public void PopulatesLiveProgressWithBattleAttemptsAndTheActiveCampaignEventId()
    {
        var result = CreateTransformer().Transform(BuildResponse());

        // Only battles with AttemptsUsed > 0 are kept: 1 standard + 3 event battles (BattleIndex 0's
        // untouched standard battle is excluded).
        Assert.Equal(4, result.LiveProgress.BattleAttempts.Count);
        Assert.Contains(result.LiveProgress.BattleAttempts, b =>
            b.TacticusCampaignId == "campaign1" && b.BattleIndex == 2 && b.AttemptsLeft == 2 && b.Type == "Standard");
        Assert.DoesNotContain(result.LiveProgress.BattleAttempts, b =>
            b.TacticusCampaignId == "campaign1" && b.BattleIndex == 0);
        Assert.All(result.LiveProgress.BattleAttempts, b => Assert.Equal("Standard", b.Type));

        Assert.Equal("eventCampaign1", result.LiveProgress.ActiveCampaignEventId?.Value);
    }

    [Fact]
    public void DistinguishesBattleAttemptsFromTwoTiersOfTheSameEventCampaignByType()
    {
        // Standard and Extremis are reported as two separate CampaignProgress entries sharing one
        // campaign id, each with its own independent (and here, colliding) BattleIndex sequence —
        // Type is the only signal that keeps their battle attempts apart once flattened together.
        var campaigns = new List<CampaignProgress>
        {
            new()
            {
                Id = "eventCampaign1",
                Name = string.Empty,
                Type = "Standard",
                Battles = [new CampaignLevel { BattleIndex = 0, AttemptsLeft = 9, AttemptsUsed = 6 }],
            },
            new()
            {
                Id = "eventCampaign1",
                Name = string.Empty,
                Type = "Extremis",
                Battles = [new CampaignLevel { BattleIndex = 0, AttemptsLeft = 4, AttemptsUsed = 2 }],
            },
        };

        var result = CreateTransformer().Transform(BuildResponse("hash-1", campaigns));

        Assert.Equal(2, result.LiveProgress.BattleAttempts.Count);
        Assert.Contains(result.LiveProgress.BattleAttempts, b =>
            b.Type == "Standard" && b.BattleIndex == 0 && b.AttemptsUsed == 6);
        Assert.Contains(result.LiveProgress.BattleAttempts, b =>
            b.Type == "Extremis" && b.BattleIndex == 0 && b.AttemptsUsed == 2);
    }

    private static readonly DateTimeOffset AfterReset = new(2026, 11, 21, 0, 30, 0, TimeSpan.Zero);

    /// <summary>The response as the Tacticus API serves it after fetching the player from the game server at
    /// <paramref name="fetchedAt"/> (<c>lastUpdatedOn</c>).</summary>
    private static PlayerResponse FetchedAt(DateTimeOffset fetchedAt, List<CampaignProgress>? campaigns = null)
    {
        var response = BuildResponse("hash-1", campaigns ?? DefaultCampaigns());
        response.Metadata!.LastUpdatedOn = fetchedAt.ToUnixTimeSeconds();
        return response;
    }

    private static BattleAttemptsBaseline BaselineOf(
        PlayerDataTransformResult stored, DateTimeOffset storedSyncedAt, DateTimeOffset now) =>
        BattleAttemptsBaseline.From(stored.LiveProgress, storedSyncedAt, now);

    [Fact]
    public void FlagsBattleAttemptsStaleWhenASyncAfterTheResetReplaysThePreviousDaysCounters()
    {
        var transformer = CreateTransformer();
        var lastSyncYesterday = transformer.Transform(FetchedAt(AfterReset.AddHours(-1)));

        var result = transformer.Transform(
            FetchedAt(AfterReset), BaselineOf(lastSyncYesterday, AfterReset.AddHours(-1), AfterReset));

        Assert.True(result.LiveProgress.BattleAttemptsStale);
        // The raw counters are kept: the next sync compares against them.
        Assert.Equal(lastSyncYesterday.LiveProgress.BattleAttempts.Count, result.LiveProgress.BattleAttempts.Count);
        Assert.NotEqual(
            lastSyncYesterday.ChunkHashes[PlayerDataChunkKeys.LiveProgress],
            result.ChunkHashes[PlayerDataChunkKeys.LiveProgress]);
    }

    [Fact]
    public void ComparesBattleAttemptsRegardlessOfTheOrderTheTacticusApiListsThem()
    {
        var transformer = CreateTransformer();
        var lastSyncYesterday = transformer.Transform(FetchedAt(AfterReset.AddHours(-1)));
        var reordered = DefaultCampaigns();
        reordered.Reverse();
        foreach (var campaign in reordered)
        {
            campaign.Battles!.Reverse();
        }

        var result = transformer.Transform(
            FetchedAt(AfterReset, reordered), BaselineOf(lastSyncYesterday, AfterReset.AddHours(-1), AfterReset));

        Assert.True(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void KeepsBattleAttemptsStaleWhileTheyStayUnchangedOnLaterSyncsTheSameDay()
    {
        var transformer = CreateTransformer();
        var lastSyncYesterday = transformer.Transform(FetchedAt(AfterReset.AddHours(-1)));
        var firstAfterReset = transformer.Transform(
            FetchedAt(AfterReset), BaselineOf(lastSyncYesterday, AfterReset.AddHours(-1), AfterReset));

        var result = transformer.Transform(
            FetchedAt(AfterReset.AddHours(1)), BaselineOf(firstAfterReset, AfterReset, AfterReset.AddHours(1)));

        Assert.True(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void TreatsChangedCountersAfterTheResetAsTodays()
    {
        var transformer = CreateTransformer();
        var lastSyncYesterday = transformer.Transform(FetchedAt(AfterReset.AddHours(-1)));
        var raidedToday = DefaultCampaigns();
        raidedToday[0].Battles![1] = new CampaignLevel { BattleIndex = 2, AttemptsLeft = 1, AttemptsUsed = 2 };

        var result = transformer.Transform(
            FetchedAt(AfterReset, raidedToday), BaselineOf(lastSyncYesterday, AfterReset.AddHours(-1), AfterReset));

        Assert.False(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void DoesNotFlagUnchangedCountersWhenThePreviousSyncWasAlreadyToday()
    {
        var transformer = CreateTransformer();
        var earlierToday = transformer.Transform(FetchedAt(AfterReset.AddMinutes(-20)));

        var result = transformer.Transform(
            FetchedAt(AfterReset.AddHours(2)), BaselineOf(earlierToday, AfterReset.AddMinutes(-20), AfterReset.AddHours(2)));

        Assert.False(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void NeverFlagsAnEmptyListOfBattleAttempts()
    {
        var transformer = CreateTransformer();
        var noAttempts = transformer.Transform(FetchedAt(AfterReset.AddHours(-1), []));

        var result = transformer.Transform(
            FetchedAt(AfterReset.AddHours(-1), []), BaselineOf(noAttempts, AfterReset.AddHours(-1), AfterReset));

        Assert.False(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void DoesNotFlagBattleAttemptsWithoutABaseline()
    {
        var result = CreateTransformer().Transform(FetchedAt(AfterReset.AddDays(-3)));

        Assert.False(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void FlagsBattleAttemptsStaleWhenTheTacticusApiFetchedThePlayerBeforeTheReset()
    {
        // The player raided after the last sync yesterday, so the replayed counters differ from the stored ones:
        // only lastUpdatedOn shows they are still yesterday's.
        var transformer = CreateTransformer();
        var earlierYesterday = transformer.Transform(FetchedAt(AfterReset.AddHours(-6)));
        var raidedLater = DefaultCampaigns();
        raidedLater[0].Battles![1] = new CampaignLevel { BattleIndex = 2, AttemptsLeft = 0, AttemptsUsed = 3 };

        var result = transformer.Transform(
            FetchedAt(AfterReset.AddHours(-1), raidedLater),
            BaselineOf(earlierYesterday, AfterReset.AddHours(-6), AfterReset));

        Assert.True(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void FlagsTheFirstSyncsAttemptsStaleWhenTheTacticusApiFetchedThePlayerBeforeTheReset()
    {
        var result = CreateTransformer().Transform(
            FetchedAt(AfterReset.AddHours(-2)), BattleAttemptsBaseline.None(AfterReset));

        Assert.True(result.LiveProgress.BattleAttemptsStale);
    }

    [Fact]
    public void IgnoresAnUnknownLastUpdatedOn()
    {
        var result = CreateTransformer().Transform(
            FetchedAt(DateTimeOffset.UnixEpoch), BattleAttemptsBaseline.None(AfterReset));

        Assert.False(result.LiveProgress.BattleAttemptsStale);
    }

    [Theory]
    [InlineData("2026-11-21T00:00:00+00:00", "2026-11-21T00:00:00+00:00")]
    [InlineData("2026-11-21T23:59:59+00:00", "2026-11-21T00:00:00+00:00")]
    // A non-UTC offset still resets at midnight UTC: 01:30 at +02:00 is 23:30 UTC the day before.
    [InlineData("2026-11-21T01:30:00+02:00", "2026-11-20T00:00:00+00:00")]
    public void TheDailyResetIsMidnightUtc(string now, string expected) =>
        Assert.Equal(
            DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            BattleAttemptsBaseline.LastDailyResetAt(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void MapsLreLanesOntoNamedAlphaBetaGammaTracksMatchingTheCatalogsLreModel()
    {
        var result = CreateTransformer().Transform(BuildResponse());

        var lre = Assert.Single(result.LreProgress);
        Assert.Equal("emperLucius", lre.Id.Value);
        Assert.NotNull(lre.Alpha);
        Assert.Single(lre.Alpha!.Encounters);
        Assert.Equal(25, lre.Alpha.Encounters[0].HighScore);
        Assert.Null(lre.Beta);
        Assert.NotNull(lre.Gamma);
        Assert.Empty(lre.Gamma!.Encounters);
    }

    [Fact]
    public void HashingIsDeterministicForIdenticalInputAndChangesWithContent()
    {
        var transformer = CreateTransformer();

        var first = transformer.Transform(BuildResponse());
        var second = transformer.Transform(BuildResponse());
        Assert.Equal(first.SourceHash, second.SourceHash);
        Assert.Equal(first.ChunkHashes[PlayerDataChunkKeys.Characters], second.ChunkHashes[PlayerDataChunkKeys.Characters]);

        var differentConfigHash = transformer.Transform(BuildResponse("hash-2"));
        Assert.NotEqual(first.SourceHash, differentConfigHash.SourceHash);
        // Content-only chunk hashes are unaffected by the configHash/version input to the aggregate hash.
        Assert.Equal(first.ChunkHashes[PlayerDataChunkKeys.Characters], differentConfigHash.ChunkHashes[PlayerDataChunkKeys.Characters]);
    }

    [Fact]
    public void ExtractsConfigHashFromMetadata()
    {
        var result = CreateTransformer().Transform(BuildResponse("a-config-hash"));

        Assert.Equal("a-config-hash", result.ConfigHash);
    }
}
