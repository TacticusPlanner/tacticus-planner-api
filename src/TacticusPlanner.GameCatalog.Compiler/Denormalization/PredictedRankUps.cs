using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Denormalization;

internal static partial class GameCatalogDenormalizer
{
    /// <summary>The game's name for an upgrade it has not revealed yet (e.g. <c>upgHpCS</c>, <c>upgDmgECS</c>).</summary>
    internal const string PlaceholderUpgradeName = "Coming soon";

    /// <summary>
    /// The ids of the game's placeholder upgrades: named <see cref="PlaceholderUpgradeName"/> and not craftable.
    /// </summary>
    public static IReadOnlySet<string> PlaceholderUpgradeIds(
        IReadOnlyDictionary<string, IReadOnlyList<GameCatalogUpgrade>> upgradesByRarity) =>
        upgradesByRarity.Values
            .SelectMany(upgrades => upgrades)
            .Where(upgrade => !upgrade.Craftable && upgrade.Label == PlaceholderUpgradeName)
            .Select(upgrade => upgrade.Id)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The served rank-up rows of a character. A row the game ships with placeholder slots (today the Adamantine2 row
    /// of every character, the upgrades from Adamantine II to III) is served as a prediction: each placeholder slot
    /// takes the upgrade of the same slot in the row before, and the row is marked <c>predicted</c>. From Diamond II on
    /// the game keeps each slot's upgrade or raises it a rarity, so repeating the previous rank's upgrades is the
    /// closest estimate that uses only upgrades the game has. Rows without placeholders are served as the game ships
    /// them, so a datamine that reveals the real upgrades replaces the prediction with no code change.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The first row has a placeholder, or a placeholder slot's previous-row upgrade is a placeholder too (two ranks
    /// in a row are not revealed); the catalog predicts one rank ahead only.
    /// </exception>
    public static IReadOnlyList<GameCatalogCharacterRankUp> PredictRankUps(
        string characterId,
        IReadOnlyList<GameCatalogCharacterRankUp> rankUps,
        IReadOnlySet<string> placeholderIds)
    {
        var served = new GameCatalogCharacterRankUp[rankUps.Count];
        for (var index = 0; index < rankUps.Count; index++)
        {
            var rankUp = rankUps[index];
            if (!rankUp.UpgradeIds.Any(placeholderIds.Contains))
            {
                served[index] = rankUp;
                continue;
            }

            var previous = index > 0
                ? rankUps[index - 1]
                : throw UnpredictableRankUp(characterId, rankUp.Rank, "it is the first rank-up row");
            if (previous.UpgradeIds.Count != rankUp.UpgradeIds.Count)
            {
                throw UnpredictableRankUp(
                    characterId, rankUp.Rank, $"the {previous.Rank} row has {previous.UpgradeIds.Count} slots, not {rankUp.UpgradeIds.Count}");
            }

            var upgradeIds = rankUp.UpgradeIds
                .Select((upgradeId, slot) =>
                {
                    if (!placeholderIds.Contains(upgradeId))
                    {
                        return upgradeId;
                    }

                    var predicted = previous.UpgradeIds[slot];
                    return placeholderIds.Contains(predicted)
                        ? throw UnpredictableRankUp(characterId, rankUp.Rank, $"slot {slot + 1} of the {previous.Rank} row is a placeholder too")
                        : predicted;
                })
                .ToArray();
            served[index] = new GameCatalogCharacterRankUp(rankUp.Rank, upgradeIds, Predicted: true);
        }

        return served;
    }

    private static InvalidOperationException UnpredictableRankUp(string characterId, string rank, string reason) =>
        new($"Dataset 'characters' character '{characterId}' rank-up row {rank} has placeholder upgrades the catalog " +
            $"cannot predict: {reason}.");
}
