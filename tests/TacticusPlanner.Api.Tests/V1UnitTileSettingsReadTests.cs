using System.Text.Json;
using TacticusPlanner.Api.Features.V1Import;
using TacticusPlanner.Domain.UserSettings;

namespace TacticusPlanner.Api.Tests;

public sealed class V1UnitTileSettingsReadTests
{
    [Fact]
    public void EveryV1TileKeyMapsToItsOwnHideFlag()
    {
        var all = string.Join(", ", V1UnitTileSettingsImport.Keys.Select(key => $"\"{key.V1Key}\": true"));

        var settings = V1UnitTileSettingsImport.Read(Parse($"{{ {all} }}"));

        Assert.NotNull(settings);
        Assert.Equal(LegendaryEventTileParts.None, settings.Hidden);
        Assert.Equal(V1UnitTileSettingsImport.Keys.Length, Enumerable.Range(0, 64)
            .Count(bit => settings.Mask.HasFlag((LegendaryEventTileParts)(1L << bit))));
    }

    [Fact]
    public void HidingBothPortraitAndNameKeepsThePortrait()
    {
        var settings = V1UnitTileSettingsImport.Read(Parse("""{ "lreTileShowUnitIcon": false, "lreTileShowUnitName": false }"""));

        Assert.Equal(LegendaryEventTileParts.Name, settings?.Hidden);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "lreTileShowUnitBias": false, "lreTileShowUnitName": "no" }""")]
    public void NoReadableTileKeyReadsAsNone(string json)
    {
        Assert.Null(V1UnitTileSettingsImport.Read(Parse(json)));
    }

    [Fact]
    public void AnAbsentBlobReadsAsNone()
    {
        Assert.Null(V1UnitTileSettingsImport.Read(null));
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
