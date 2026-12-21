using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class PredictedMowLevelsTests
{
    private static readonly Lazy<GameCatalogCompilation> Catalog = new(GameCatalogCompiler.Compile);

    private static GameCatalogMowUpgradeCostView Rung(int level, int gold, int badges, int? forge) =>
        new(level, gold, 0, new("Mythic", badges), forge is { } amount ? new("Mythic", amount) : null, 50);

    [Fact]
    public void PredictedRungsContinueTheLastStepUpToLevelSixtyFive()
    {
        var served = GameCatalogDenormalizer.PredictMowUpgradeCosts([Rung(59, 120_000, 4, 4), Rung(60, 125_000, 5, 5)]);

        Assert.Equal([59, 60, 61, 62, 63, 64, 65], served.Select(rung => rung.Level));
        var predicted = served.Skip(2).ToArray();
        Assert.All(predicted, rung => Assert.True(rung.Predicted));
        Assert.Equal([130_000, 135_000, 140_000, 145_000, 150_000], predicted.Select(rung => rung.Gold));
        Assert.Equal([6, 7, 8, 9, 10], predicted.Select(rung => rung.Badges.Amount));
        Assert.Equal([6, 7, 8, 9, 10], predicted.Select(rung => rung.ForgeBadges!.Amount));
        Assert.All(predicted, rung => Assert.Equal(("Mythic", 50, 0), (rung.Badges.Rarity, rung.Components, rung.Salvage)));
        Assert.All(served.Take(2), rung => Assert.Null(rung.Predicted));
    }

    [Fact]
    public void ALadderThatReachesSixtyFiveIsServedAsShipped()
    {
        GameCatalogMowUpgradeCostView[] rungs = [Rung(64, 1, 1, null), Rung(65, 2, 2, null)];

        Assert.Equal(rungs, GameCatalogDenormalizer.PredictMowUpgradeCosts(rungs));
    }

    [Fact]
    public void RecipesRepeatTheirLastRowUpToLevelSixtyFive()
    {
        var ability = new GameCatalogMowAbility("Beam", [["a", "b", "c"], ["d", "e", "f"]]);

        var served = GameCatalogDenormalizer.PredictMowRecipes(ability);

        Assert.Equal(64, served.Recipes.Count);
        Assert.Equal(["a", "b", "c"], served.Recipes[0]);
        Assert.All(served.Recipes.Skip(1), row => Assert.Equal(["d", "e", "f"], row));
    }

    [Fact]
    public void TheServedLadderPredictsSixtyOneToSixtyFive()
    {
        var rungs = Catalog.Value.MowUpgradeCostViews;

        Assert.Equal(65, rungs[^1].Level);
        Assert.Equal([61, 62, 63, 64, 65], rungs.Where(rung => rung.Predicted == true).Select(rung => rung.Level));
        Assert.Equal(150_000, rungs[^1].Gold);
        Assert.Equal(new GameCatalogAmountByRarity("Mythic", 10), rungs[^1].Badges);
    }

    [Fact]
    public void EveryServedMowAbilityHasARecipeForEveryLevelUpToSixtyFive()
    {
        foreach (var mow in Catalog.Value.MowList)
        {
            var raw = Assert.Single(Catalog.Value.Mows, item => item.Id == mow.Id);
            foreach (var (served, game) in new[] { (mow.PrimaryAbility, raw.PrimaryAbility), (mow.SecondaryAbility, raw.SecondaryAbility) })
            {
                Assert.Equal(64, served.Recipes.Count);
                Assert.Equal(game.Recipes, served.Recipes.Take(game.Recipes.Count));
                Assert.All(served.Recipes.Skip(game.Recipes.Count), row => Assert.Equal(game.Recipes[^1], row));
            }
        }
    }
}
