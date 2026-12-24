using System.Text.RegularExpressions;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Denormalization;

internal static partial class GameCatalogDenormalizer
{
    [GeneratedRegex(@"^\d+\.\d+\z")]
    private static partial Regex MajorMinorVersion();

    /// <summary>
    /// Checks the curated <c>character-added-versions</c> file: the game version (<c>major.minor</c>) whose files first
    /// held each character, or <c>null</c> for one from before the datamine's first version.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A curated id is not a character, a version is not <c>major.minor</c>, or a character is not listed, so a datamine
    /// bump with a new character fails until its version is recorded.
    /// </exception>
    public static IReadOnlyDictionary<string, string?> ReadCharacterAddedVersions(
        IReadOnlyDictionary<string, string?> curated,
        IReadOnlyDictionary<string, GameCatalogFactionUnits> unitsByFaction)
    {
        var characterIds = unitsByFaction.Values
            .SelectMany(faction => faction.Characters)
            .Select(character => character.Id)
            .ToHashSet(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var (characterId, version) in curated)
        {
            if (!characterIds.Contains(characterId))
            {
                errors.Add($"'{characterId}' is not a character");
            }

            if (version is not null && !MajorMinorVersion().IsMatch(version))
            {
                errors.Add($"'{characterId}' has version '{version}' (expected major.minor, such as '1.45', or null)");
            }
        }

        errors.AddRange(characterIds
            .Where(characterId => !curated.ContainsKey(characterId))
            .Order(StringComparer.Ordinal)
            .Select(characterId => $"'{characterId}' has no entry: add the game version that added it"));

        return errors.Count == 0
            ? curated
            : throw new InvalidOperationException(
                $"GameCatalog dataset '{GameCatalogDatasets.CharacterAddedVersions}': {string.Join("; ", errors)}.");
    }
}
