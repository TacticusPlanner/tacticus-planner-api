using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class PredictedRankUpsTests
{
    private static readonly Lazy<GameCatalogCompilation> Catalog = new(GameCatalogCompiler.Compile);

    private static readonly HashSet<string> Placeholders = new(["upgHpECS", "upgHpCS"], StringComparer.Ordinal);

    private static GameCatalogCharacterRankUp Row(string rank, params string[] upgradeIds) => new(rank, upgradeIds);

    [Fact]
    public void APlaceholderRowRepeatsThePreviousRowAndIsMarkedPredicted()
    {
        var served = GameCatalogDenormalizer.PredictRankUps(
            "hero",
            [Row("Adamantine1", "a", "b", "c", "d", "e", "f"), Row("Adamantine2", "upgHpECS", "upgHpCS", "upgHpECS", "upgHpCS", "upgHpECS", "upgHpCS")],
            Placeholders);

        Assert.Null(served[0].Predicted);
        Assert.Equal(["a", "b", "c", "d", "e", "f"], served[1].UpgradeIds);
        Assert.Equal(("Adamantine2", true), (served[1].Rank, served[1].Predicted));
    }

    [Fact]
    public void OnlyThePlaceholderSlotsOfAPartlyRevealedRowArePredicted()
    {
        var served = GameCatalogDenormalizer.PredictRankUps(
            "hero",
            [Row("Adamantine1", "a", "b", "c", "d", "e", "f"), Row("Adamantine2", "x", "upgHpCS", "y", "upgHpCS", "z", "upgHpCS")],
            Placeholders);

        Assert.Equal(["x", "b", "y", "d", "z", "f"], served[1].UpgradeIds);
        Assert.True(served[1].Predicted);
    }

    [Fact]
    public void RowsWithoutPlaceholdersAreServedAsTheGameShipsThem()
    {
        GameCatalogCharacterRankUp[] rows = [Row("Stone1", "a", "b", "c", "d", "e", "f"), Row("Stone2", "g", "h", "i", "j", "k", "l")];

        Assert.Equal(rows, GameCatalogDenormalizer.PredictRankUps("hero", rows, Placeholders));
    }

    [Fact]
    public void TwoUnrevealedRanksInARowFailNamingTheCharacter()
    {
        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.PredictRankUps(
            "hero",
            [Row("Adamantine1", "a", "upgHpCS", "c", "d", "e", "f"), Row("Adamantine2", "upgHpECS", "upgHpCS", "c", "d", "e", "f")],
            Placeholders));

        Assert.Contains("'hero'", error.Message, StringComparison.Ordinal);
        Assert.Contains("Adamantine1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFirstRowPlaceholderFails()
    {
        Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.PredictRankUps(
            "hero", [Row("Stone1", "upgHpCS", "b", "c", "d", "e", "f")], Placeholders));
    }

    [Fact]
    public void ThePlaceholdersAreTheGamesComingSoonUpgrades()
    {
        var placeholders = GameCatalogDenormalizer.PlaceholderUpgradeIds(Catalog.Value.UpgradesByRarity);

        Assert.Subset(
            placeholders.ToHashSet(StringComparer.Ordinal),
            new HashSet<string>(["upgArmCS", "upgArmECS", "upgDmgCS", "upgDmgECS", "upgHpCS", "upgHpECS"], StringComparer.Ordinal));
        Assert.All(placeholders, id => Assert.Equal(
            GameCatalogDenormalizer.PlaceholderUpgradeName,
            Assert.Single(Catalog.Value.Upgrades, upgrade => upgrade.Id == id).Label));
    }

    [Fact]
    public void EveryServedCharacterGetsAPredictedAdamantineThreeRowFromItsAdamantineTwoRow()
    {
        var placeholders = GameCatalogDenormalizer.PlaceholderUpgradeIds(Catalog.Value.UpgradesByRarity);

        foreach (var character in Catalog.Value.CharacterViews)
        {
            var served = character.RankUpUpgrades;
            Assert.All(served, rankUp => Assert.DoesNotContain(rankUp.UpgradeIds, placeholders.Contains));
            var last = served[^1];
            Assert.Equal(("Adamantine2", true), (last.Rank, last.Predicted));
            Assert.Equal(served[^2].UpgradeIds, last.UpgradeIds);
            Assert.All(served.SkipLast(1), rankUp => Assert.Null(rankUp.Predicted));
        }
    }

    [Fact]
    public void TheRawCharactersKeepTheGamesPlaceholderRow()
    {
        var tigurius = Assert.Single(Catalog.Value.Characters, character => character.Id == "ultraTigurius");

        Assert.Equal(["upgHpECS", "upgHpCS", "upgDmgECS", "upgDmgCS", "upgArmECS", "upgArmCS"], tigurius.RankUpUpgrades[^1].UpgradeIds);
    }
}
