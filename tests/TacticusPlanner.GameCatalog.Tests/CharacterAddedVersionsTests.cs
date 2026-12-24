using System.Text.Json;
using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class CharacterAddedVersionsTests
{
    private static readonly IReadOnlyDictionary<string, GameCatalogFactionUnits> Units =
        GameCatalogDenormalizer.ReadDatamineUnits(
            new Dictionary<string, DatamineLineupUnit>
            {
                ["oldUnit"] = Unit(),
                ["newUnit"] = Unit(),
            },
            new Dictionary<string, DatamineAbility?>());

    private static DatamineLineupUnit Unit() =>
        new("Unit", "Ultramarines", "Imperial", "Rare", 3, null, new DatamineLineupStats(100, 20, 15), [], [],
            null, null, null, null);

    [Fact]
    public void AFullListIsKeptAsCurated()
    {
        var curated = new Dictionary<string, string?> { ["oldUnit"] = null, ["newUnit"] = "1.45" };

        Assert.Equal(curated, GameCatalogDenormalizer.ReadCharacterAddedVersions(curated, Units));
    }

    [Theory]
    [InlineData("newUnit", "1.45.68", "'newUnit' has version '1.45.68'")]
    [InlineData("newUnit", "", "'newUnit' has version ''")]
    [InlineData("missing", "1.45", "'missing' is not a character")]
    [InlineData("missing", "1.45", "'newUnit' has no entry")]
    public void ACurationThatDisagreesWithTheDatamineFailsTheLoad(string characterId, string version, string message)
    {
        var curated = new Dictionary<string, string?> { ["oldUnit"] = null, [characterId] = version };

        var error = Assert.Throws<InvalidOperationException>(
            () => GameCatalogDenormalizer.ReadCharacterAddedVersions(curated, Units));

        Assert.Contains("'character-added-versions'", error.Message, StringComparison.Ordinal);
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheVersionIsServedOnlyForCharactersThatHaveOne()
    {
        var characters = GameCatalogCompiler.Compile().CharacterViews
            .ToDictionary(character => character.Id, StringComparer.Ordinal);

        Assert.Equal("1.45", characters["astarLibrarian"].AddedInVersion);
        Assert.Null(characters["ultraCalgar"].AddedInVersion);
        Assert.DoesNotContain(
            "addedInVersion",
            JsonSerializer.Serialize(characters["ultraCalgar"], JsonSerializerOptions.Web),
            StringComparison.Ordinal);
    }
}
