using TacticusPlanner.GameCatalog.Models;
using TacticusPlanner.GameCatalog.Validation;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class BlackstonePricesValidationTests
{
    private static GameCatalogBlackstonePriceRule Rule(string pattern = "gems", double? bs = 1, string basis = "market", string? per = null) =>
        new(pattern, bs, basis, per, "test");

    private static GameCatalogBlackstonePrices Validate(params GameCatalogBlackstonePriceRule[] rules) =>
        GameCatalogValidator.ValidBlackstonePrices([new GameCatalogBlackstonePrices(rules)]);

    [Fact]
    public void AValidListIsReturned()
    {
        var prices = Validate(
            Rule(),
            Rule("hero_(?<unit>.+)", 35, "projected", "unlockShard"),
            Rule("stamina_.+", null, "unpriced"));

        Assert.Equal(3, prices.Rules.Count);
    }

    [Fact]
    public void TheListMustBeOneRecord()
    {
        Assert.Throws<InvalidOperationException>(() => GameCatalogValidator.ValidBlackstonePrices([]));
        Assert.Throws<InvalidOperationException>(() => GameCatalogValidator.ValidBlackstonePrices(
            [new GameCatalogBlackstonePrices([Rule()]), new GameCatalogBlackstonePrices([Rule()])]));
    }

    [Fact]
    public void TheListMustHaveRules() =>
        Assert.Throws<InvalidOperationException>(() => Validate());

    [Theory]
    [InlineData("")]
    [InlineData("(unclosed")]
    public void APatternMustBeAValidRegularExpression(string pattern) =>
        Assert.Throws<InvalidOperationException>(() => Validate(Rule(pattern)));

    [Theory]
    [InlineData("chest")]
    [InlineData("unknown")]
    [InlineData("Market")]
    public void ABasisMustBeOneARuleMayName(string basis) =>
        Assert.Throws<InvalidOperationException>(() => Validate(Rule(basis: basis)));

    [Fact]
    public void AnUnpricedRuleWithAPriceFailsTheLoad() =>
        Assert.Throws<InvalidOperationException>(() => Validate(Rule(bs: 1, basis: "unpriced")));

    [Fact]
    public void APricedRuleWithNoPriceFailsTheLoad() =>
        Assert.Throws<InvalidOperationException>(() => Validate(Rule(bs: null)));

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void APriceMustBeFiniteAndNotNegative(double bs) =>
        Assert.Throws<InvalidOperationException>(() => Validate(Rule(bs: bs)));

    [Theory]
    [InlineData("hero_(?<unit>.+)", "perShard")]
    [InlineData("hero_.+", "unlockShard")]
    public void PerMustBeUnlockShardWithAUnitGroup(string pattern, string per) =>
        Assert.Throws<InvalidOperationException>(() => Validate(Rule(pattern, per: per)));
}
