using System.Text.RegularExpressions;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Validation;

public static partial class GameCatalogValidator
{
    private const string UnlockShardPer = "unlockShard";

    /// <summary>
    /// The one record of the curated Blackstone price list, checked before the offers dataset is priced with it: every
    /// rule has a valid regular expression, a basis a rule may name, a non-negative price exactly when its basis is not
    /// <c>unpriced</c>, and a <c>per</c> of <c>unlockShard</c> (with a <c>unit</c> group) or none.
    /// </summary>
    /// <exception cref="InvalidOperationException">The list does not hold together.</exception>
    public static GameCatalogBlackstonePrices ValidBlackstonePrices(IReadOnlyList<GameCatalogBlackstonePrices> records)
    {
        if (records.Count != 1)
        {
            throw Invalid($"must hold exactly one record, not {records.Count}");
        }

        var prices = records[0];
        if (prices.Rules is not { Count: > 0 })
        {
            throw Invalid("has no rules");
        }

        foreach (var rule in prices.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Pattern))
            {
                throw Invalid("has a rule with an empty pattern");
            }

            Regex pattern;
            try
            {
                pattern = new Regex(rule.Pattern, RegexOptions.CultureInvariant);
            }
            catch (ArgumentException exception)
            {
                throw Invalid($"rule '{rule.Pattern}' is not a valid regular expression ({exception.Message})");
            }

            if (!GameCatalogOfferPriceBasis.RuleBases.Contains(rule.Basis))
            {
                throw Invalid($"rule '{rule.Pattern}' has basis '{rule.Basis}' (allowed: {string.Join(", ", GameCatalogOfferPriceBasis.RuleBases)})");
            }

            var unpriced = rule.Basis == GameCatalogOfferPriceBasis.Unpriced;
            if (unpriced != (rule.Bs is null))
            {
                throw Invalid(unpriced
                    ? $"rule '{rule.Pattern}' is unpriced but has a price"
                    : $"rule '{rule.Pattern}' has basis '{rule.Basis}' but no price");
            }

            if (rule.Bs is < 0 || rule.Bs is double bs && !double.IsFinite(bs))
            {
                throw Invalid($"rule '{rule.Pattern}' has a negative or non-finite price");
            }

            if (rule.Per is not null && (rule.Per != UnlockShardPer || !pattern.GetGroupNames().Contains("unit")))
            {
                throw Invalid($"rule '{rule.Pattern}' has per '{rule.Per}' (allowed: {UnlockShardPer}, with a 'unit' group)");
            }
        }

        return prices;

        static InvalidOperationException Invalid(string message) =>
            new($"GameCatalog dataset '{GameCatalogDatasets.BlackstonePrices}' {message}.");
    }
}
