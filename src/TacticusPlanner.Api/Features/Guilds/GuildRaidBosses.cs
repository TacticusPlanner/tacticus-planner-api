using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>A boss × rarity pair of the filter: the main boss's unit set and a difficulty. It covers the boss and its
/// two primes at that rarity (spec: guild-raid-performance).</summary>
public sealed record GuildRaidBossPick(string BossId, GuildRaidDifficulty Difficulty)
{
    /// <summary>Parses <c>&lt;bossId&gt;:&lt;difficulty&gt;</c>; the difficulty is read case-insensitively by name.</summary>
    public static bool TryParse(string? value, out GuildRaidBossPick pick)
    {
        pick = null!;
        var separator = value?.LastIndexOf(':') ?? -1;
        if (value is null || separator <= 0 || separator == value.Length - 1)
        {
            return false;
        }

        var difficulty = value[(separator + 1)..];
        if (!difficulty.All(char.IsLetter)
            || !Enum.TryParse<GuildRaidDifficulty>(difficulty, ignoreCase: true, out var parsed))
        {
            return false;
        }

        pick = new GuildRaidBossPick(value[..separator], parsed);
        return true;
    }
}

/// <summary>A boss × rarity pair the season fought, with the lowest set it was fought in.</summary>
public sealed record GuildRaidAvailableBoss(string BossId, GuildRaidDifficulty Difficulty, int Set);

/// <summary>Which boss each stored hit belongs to, and the pairs a season offers.</summary>
public static class GuildRaidBosses
{
    private const string BossEncounterType = "Boss";

    /// <summary>
    /// A hit's boss: its own unit set for a main-boss hit; otherwise the main boss of its difficulty and set in the
    /// season's catalog configuration, else the unit set of a main-boss hit on the same difficulty and set; else null.
    /// </summary>
    /// <remarks>A configuration tier is its rarity; <see cref="GuildRaidAttack.Tier"/> is the API's loop-counting
    /// tier, so the position is the hit's difficulty and set.</remarks>
    public static Func<GuildRaidAttack, string?> BossOf(
        IReadOnlyList<GuildRaidAttack> attacks, GameCatalogRaidBossSeasonView? catalogSeason)
    {
        var byPosition = (catalogSeason?.Tiers ?? [])
            .SelectMany(tier => tier.Sets.Select(set => (
                Position: (tier.Tier, set.Set),
                Boss: set.Encounters.FirstOrDefault(encounter =>
                    string.Equals(encounter.EncounterType, BossEncounterType, StringComparison.OrdinalIgnoreCase))?.UnitSetId)))
            .Where(entry => entry.Boss is not null)
            .GroupBy(entry => entry.Position)
            .ToDictionary(group => group.Key, group => group.First().Boss!);
        var byHits = attacks
            .Where(attack => attack.EncounterType == GuildRaidEncounterType.Boss)
            .GroupBy(attack => (attack.Difficulty, attack.Set))
            .ToDictionary(group => group.Key, group => group.First().UnitSetId);

        return attack => attack.EncounterType == GuildRaidEncounterType.Boss
            ? attack.UnitSetId
            : byPosition.TryGetValue(((int)attack.Difficulty, attack.Set), out var boss)
                ? boss
                : byHits.GetValueOrDefault((attack.Difficulty, attack.Set));
    }

    /// <summary>Every pair with a hit in the season, with the lowest set it was fought in, sorted by difficulty and
    /// boss id.</summary>
    public static IReadOnlyList<GuildRaidAvailableBoss> Available(
        IEnumerable<GuildRaidAttack> attacks, Func<GuildRaidAttack, string?> bossOf) =>
        [.. attacks
            .Select(attack => (Boss: bossOf(attack), attack.Difficulty, attack.Set))
            .Where(entry => entry.Boss is not null)
            .GroupBy(entry => (entry.Boss!, entry.Difficulty))
            .Select(group => new GuildRaidAvailableBoss(group.Key.Item1, group.Key.Difficulty, group.Min(entry => entry.Set)))
            .OrderBy(pair => pair.Difficulty)
            .ThenBy(pair => pair.BossId, StringComparer.Ordinal)];

    /// <summary>How many of a season's highest sets repeat after the first pass: the loop.</summary>
    public const int LoopSets = 5;

    /// <summary>
    /// The loop as pairs: the main bosses of the <see cref="LoopSets"/> highest sets, by difficulty then set, both
    /// descending. The sets come from the season's catalog configuration, else from the sets with a hit.
    /// </summary>
    /// <remarks>A configuration tier is its rarity, as in <see cref="BossOf"/>.</remarks>
    public static IReadOnlyList<GuildRaidBossPick> Automatic(
        IReadOnlyList<GuildRaidAttack> attacks,
        Func<GuildRaidAttack, string?> bossOf,
        GameCatalogRaidBossSeasonView? catalogSeason)
    {
        var configured = (catalogSeason?.Tiers ?? [])
            .Where(tier => Enum.IsDefined((GuildRaidDifficulty)tier.Tier))
            .SelectMany(tier => tier.Sets.Select(set => (
                Difficulty: (GuildRaidDifficulty)tier.Tier,
                set.Set,
                Boss: set.Encounters.FirstOrDefault(encounter =>
                    string.Equals(encounter.EncounterType, BossEncounterType, StringComparison.OrdinalIgnoreCase))?.UnitSetId)))
            .Where(set => set.Boss is not null)
            .ToList();
        var sets = configured.Count > 0
            ? configured
            : [.. attacks
                .Select(attack => (attack.Difficulty, attack.Set, Boss: bossOf(attack)))
                .Where(set => set.Boss is not null)];
        return Sorted(sets
            .DistinctBy(set => (set.Difficulty, set.Set))
            .OrderByDescending(set => set.Difficulty)
            .ThenByDescending(set => set.Set)
            .Take(LoopSets)
            .Select(set => new GuildRaidBossPick(set.Boss!, set.Difficulty)));
    }

    public static IReadOnlyList<GuildRaidBossPick> Sorted(IEnumerable<GuildRaidBossPick> picks) =>
        [.. picks.Distinct().OrderBy(pick => pick.Difficulty).ThenBy(pick => pick.BossId, StringComparer.Ordinal)];
}

/// <summary>One encounter of a season's catalog configuration, by its position: the same difficulty, set and encounter
/// index the summary's enemies and the loop rows carry.</summary>
public sealed record GuildRaidEncounterPosition(
    GuildRaidDifficulty Difficulty, int Set, int EncounterIndex, GuildRaidEncounterType EncounterType, string UnitSetId);

/// <summary>The encounters a guild can note modifiers on (spec: guild-raid-settings).</summary>
public static class GuildRaidEncounters
{
    /// <summary>Every encounter of the Legendary and Mythic sets in <paramref name="catalogSeason"/>, in fight order:
    /// difficulty, then set, then encounter index. Empty when the catalog lacks the season's configuration.</summary>
    /// <remarks>A configuration tier is its rarity, as the raid status reads it: tier 4 is Legendary, tier 5
    /// Mythic.</remarks>
    public static IReadOnlyList<GuildRaidEncounterPosition> LegendaryAndMythic(GameCatalogRaidBossSeasonView? catalogSeason) =>
        [.. (catalogSeason?.Tiers ?? [])
            .Where(tier => tier.Tier is (int)GuildRaidDifficulty.Legendary or (int)GuildRaidDifficulty.Mythic)
            .SelectMany(tier => tier.Sets.SelectMany(set => set.Encounters.Select(encounter => new GuildRaidEncounterPosition(
                (GuildRaidDifficulty)tier.Tier,
                set.Set,
                encounter.EncounterIndex,
                string.Equals(encounter.EncounterType, "Boss", StringComparison.OrdinalIgnoreCase)
                    ? GuildRaidEncounterType.Boss
                    : GuildRaidEncounterType.SideBoss,
                encounter.UnitSetId))))
            .OrderBy(encounter => encounter.Difficulty)
            .ThenBy(encounter => encounter.Set)
            .ThenBy(encounter => encounter.EncounterIndex)];
}
