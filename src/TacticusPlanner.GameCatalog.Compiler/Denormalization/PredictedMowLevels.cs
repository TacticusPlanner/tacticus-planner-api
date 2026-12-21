using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Denormalization;

internal static partial class GameCatalogDenormalizer
{
    /// <summary>
    /// The highest MoW ability level the catalog predicts up to. The game ships characters' Adamantine II → III
    /// upgrades as placeholders whose last slot needs XP level 65, so the next cap is expected at 65 while the MoW
    /// cost ladder still stops at 60. Rungs and recipes the game ships always win: past 65 nothing is predicted.
    /// </summary>
    public const int PredictedMaxMowAbilityLevel = 65;

    /// <summary>
    /// Appends predicted rungs to the served MoW cost ladder up to <see cref="PredictedMaxMowAbilityLevel"/>, each
    /// marked <c>predicted</c>. Each predicted rung continues the ladder's last step: gold, badges and forge badges
    /// grow by the difference between the last two game rungs (51–60 add 5,000 gold and one Mythic badge and forge
    /// badge per level, so 61–65 cost 130,000–150,000 gold and 6–10 of each), at the last rung's rarities, and
    /// salvage and components stay at the last rung's (components cap at 50 from level 50).
    /// </summary>
    public static IReadOnlyList<GameCatalogMowUpgradeCostView> PredictMowUpgradeCosts(
        IReadOnlyList<GameCatalogMowUpgradeCostView> rungs)
    {
        if (rungs is not [.., var previous, var last] || last.Level >= PredictedMaxMowAbilityLevel)
        {
            return rungs;
        }

        var goldStep = last.Gold - previous.Gold;
        var badgeStep = last.Badges.Amount - previous.Badges.Amount;
        var forgeStep = (last.ForgeBadges?.Amount ?? 0) - (previous.ForgeBadges?.Amount ?? 0);
        var predicted = Enumerable.Range(1, PredictedMaxMowAbilityLevel - last.Level)
            .Select(step => new GameCatalogMowUpgradeCostView(
                last.Level + step,
                last.Gold + goldStep * step,
                last.Salvage,
                last.Badges with { Amount = last.Badges.Amount + badgeStep * step },
                last.ForgeBadges is { } forge ? forge with { Amount = forge.Amount + forgeStep * step } : null,
                last.Components,
                Predicted: true));
        return [.. rungs, .. predicted];
    }

    /// <summary>
    /// Extends a MoW ability's recipes (one row per level from 2) to <see cref="PredictedMaxMowAbilityLevel"/> by
    /// repeating its last game row: the game ships no newer upgrades to extrapolate. Which levels are predicted is
    /// read from the cost ladder's <c>predicted</c> rungs, so the recipes carry no marker of their own.
    /// </summary>
    public static GameCatalogMowAbility PredictMowRecipes(GameCatalogMowAbility ability)
    {
        var rows = PredictedMaxMowAbilityLevel - 1;
        return ability.Recipes is [.., var last] && ability.Recipes.Count < rows
            ? ability with { Recipes = [.. ability.Recipes, .. Enumerable.Repeat(last, rows - ability.Recipes.Count)] }
            : ability;
    }
}
