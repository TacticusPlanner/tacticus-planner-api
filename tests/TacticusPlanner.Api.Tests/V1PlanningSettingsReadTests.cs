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

    private static V1PlanningSettingsImportData Read(string json) =>
        V1PlanningSettingsImport.Read(JsonDocument.Parse(json).RootElement.Clone());
}
