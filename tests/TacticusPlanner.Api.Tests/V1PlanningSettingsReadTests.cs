using System.Text.Json;
using TacticusPlanner.Api.Features.V1Import;

namespace TacticusPlanner.Api.Tests;

public sealed class V1PlanningSettingsReadTests
{
    [Fact]
    public void DailyEnergyIsRead()
    {
        Assert.Equal(V1PlanningSettingsImportData.Valid(538), Read("""{ "dailyEnergy": 538, "shardsEnergy": 60 }"""));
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
