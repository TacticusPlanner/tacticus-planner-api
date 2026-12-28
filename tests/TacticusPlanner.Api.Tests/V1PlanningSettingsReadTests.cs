using System.Text.Json;
using TacticusPlanner.Api.Features.V1Import;
using TacticusPlanner.Domain.UserSettings;

namespace TacticusPlanner.Api.Tests;

public sealed class V1PlanningSettingsReadTests
{
    [Fact]
    public void DailyEnergyIsRead()
    {
        Assert.Equal(V1PlanningSettingsImportData.Valid(538), Read("""{ "dailyEnergy": 538, "shardsEnergy": 60 }"""));
    }

    [Fact]
    public void FarmOrderAndStrategyAreRead()
    {
        var totalMaterials = Read("""{ "dailyEnergy": 288, "farmPreferences": { "order": 1 }, "farmStrategy": 4 }""");
        var byPriority = Read("""{ "dailyEnergy": 288, "farmPreferences": { "order": 0 }, "farmStrategy": 2 }""");
        var unknown = Read("""{ "dailyEnergy": 288, "farmPreferences": { "order": 9 }, "farmStrategy": "x" }""");

        Assert.True(totalMaterials.CombineGoals);
        Assert.True(totalMaterials.Locations is { FewerRaids: true, AllLocations: false, Excluded.Count: 0 });
        Assert.False(byPriority.CombineGoals);
        Assert.True(byPriority.Locations is { FewerRaids: false, AllLocations: true, Excluded.Count: 0 });
        Assert.Equal((null, null), (unknown.CombineGoals, unknown.Locations));
    }

    [Fact]
    public void TheCustomMatrixBecomesTheLocationsItLeavesOut()
    {
        var data = Read("""
            {
              "dailyEnergy": 288,
              "farmStrategy": 3,
              "customSettings": {
                "0": ["Elite", "Extremis", "Mirror", "Standard"],
                "Shard": ["Elite", "Extremis", "Early", "Mirror", "Standard", "Normal"],
                "Mythic Shard": ["Extremis"]
              }
            }
            """);

        Assert.Equal(
            [
                new RaidLocation(RaidMaterial.Common, RaidCampaignType.Normal),
                new RaidLocation(RaidMaterial.Common, RaidCampaignType.Early),
            ],
            data.Locations!.Excluded);
        Assert.True(data.Locations.Custom);
    }

    [Fact]
    public void ASavedMatrixIsIgnoredWhileAnotherStrategyIsOn()
    {
        var data = Read("""{ "dailyEnergy": 288, "farmStrategy": 0, "customSettings": { "0": [] } }""");

        Assert.Empty(data.Locations!.Excluded);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{ "dailyEnergy": null }""")]
    public void NoDailyEnergyIsMissing(string json)
    {
        Assert.Equal(V1PlanningSettingsImportData.Missing(), Read(json));
        Assert.Equal(V1PlanningSettingsImportData.Missing(), V1PlanningSettingsImport.Read(null));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{ "dailyEnergy": "538" }""")]
    [InlineData("""{ "dailyEnergy": 0 }""")]
    public void AnUnusableDailyEnergyIsInvalid(string json)
    {
        Assert.Equal(V1PlanningSettingsImportData.Invalid(), Read(json));
    }

    [Theory]
    [InlineData(100, 288)]
    [InlineData(288, 288)]
    [InlineData(333, 288)] // halfway between 288 and 378
    [InlineData(338, 378)]
    [InlineData(938, 938)]
    [InlineData(5000, 938)]
    public void EnergyMapsToTheNearestTier(double v1Energy, int expected)
    {
        Assert.Equal(expected, V1PlanningSettingsImport.NearestTier(v1Energy));
    }

    [Fact]
    public void TypedBooksPerDayBecomeXpOfTheirRarity()
    {
        var income = ReadXpIncome("""{ "manualCodicesPerDay": 2.5, "defaultCodexToUse": 3, "arenaLeague": 0 }""");

        Assert.Equal(new V1XpIncome(6_250, null, "Epic"), income);
    }

    [Fact]
    public void AChangedBookRarityAloneIsRead()
    {
        Assert.Equal(new V1XpIncome(null, null, "Epic"), ReadXpIncome("""{ "defaultCodexToUse": 3 }"""));
    }

    [Fact]
    public void ChangedCalculatorAnswersAreRead()
    {
        var income = ReadXpIncome("""
            {
              "manualCodicesPerDay": 0, "arenaLeague": 2, "loopsRaids": "yes", "clearRarity": 5, "additionalBosses": 1,
              "raidLoops": 3, "extraBossesAfterLoop": 4, "useATForCodices": "yes", "hasBlueStarMoW": "yes",
              "incursionLegendaryLevel": "M", "onslaughtMythicWinged": true, "eliteEnergyPerDay": 100,
              "nonEliteEnergyPerDay": 60, "additionalCodicesPerWeek": 2, "defaultCodexToUse": 5
            }
            """)!;

        Assert.Equal((null, "Mythic"), (income.XpPerDay, income.BookRarity));
        Assert.Equal(
            new XpIncomeCalculator
            {
                ArenaLeague = XpArenaLeague.ChapterMaster,
                LoopsRaids = true,
                RaidClearRarity = XpRaidRarity.Mythic,
                ExtraRaidBosses = 1,
                RaidLoops = 3,
                ExtraBossesAfterLoops = 4,
                BuysBooksFromRogueTrader = true,
                HasBlueStarMow = true,
                IncursionLevel = XpIncursionLevel.Mythic,
                OnslaughtsMythicWinged = true,
                EliteEnergyPerDay = 100,
                NonEliteEnergyPerDay = 60,
                CrusadeBooksPerWeek = 0,
                OtherXpPerWeek = 125_000,
            },
            income.Calculator);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""
        {
          "manualCodicesPerDay": 0, "arenaLeague": 0, "loopsRaids": "no", "clearRarity": 3, "additionalBosses": 0,
          "raidLoops": 1, "extraBossesAfterLoop": 0, "useATForCodices": "no", "hasBlueStarMoW": "no",
          "incursionLegendaryLevel": "L12", "onslaughtMythicWinged": false, "eliteEnergyPerDay": 0,
          "nonEliteEnergyPerDay": 0, "additionalCodicesPerWeek": 0, "defaultCodexToUse": 4
        }
        """)]
    public void AnXpIncomeThePlayerNeverSetIsNotRead(string json)
    {
        Assert.Null(ReadXpIncome(json));
    }

    [Fact]
    public void OutOfRangeAndUnusableXpValuesAreMadeSafe()
    {
        var income = ReadXpIncome("""
            { "manualCodicesPerDay": 1e12, "raidLoops": -4, "eliteEnergyPerDay": "x", "arenaLeague": 77, "clearRarity": 9 }
            """)!;

        Assert.Equal(UserSettingsData.MaxXpPerDay, income.XpPerDay);
        Assert.Equal(
            (0, 0, XpArenaLeague.ChapterMaster, XpRaidRarity.Mythic),
            (income.Calculator!.RaidLoops, income.Calculator.EliteEnergyPerDay, income.Calculator.ArenaLeague,
                income.Calculator.RaidClearRarity));
    }

    private static V1XpIncome? ReadXpIncome(string json) => V1XpIncomeReader.Read(Parse(json));

    private static V1PlanningSettingsImportData Read(string json) => V1PlanningSettingsImport.Read(Parse(json));

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
