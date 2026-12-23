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

/// <summary>What decides a hit's boss: where it was made, and on which unit set.</summary>
public sealed record GuildRaidEncounter(
    GuildRaidDifficulty Difficulty, int Set, GuildRaidEncounterType EncounterType, string UnitSetId);

/// <summary>Which boss each stored hit belongs to, and the pairs a season offers.</summary>
public static class GuildRaidBosses
{
    private const string BossEncounterType = "Boss";

    /// <summary>
    /// A hit's boss: its own unit set for a main-boss hit; otherwise the unit set of a main-boss hit on the same
    /// difficulty and set, else the main boss of that difficulty and set in the season's catalog configuration when that
    /// set lists the hit's unit set among its encounters; else null.
    /// </summary>
    /// <remarks>
    /// The season's own boss hits come first: the catalog holds today's layout of each configuration, and an older
    /// season of the same configuration may have fought another boss on that set (season 111 fought Avatar on Mythic 2,
    /// where configuration 2 now has Belisarius).
    /// A configuration tier is its rarity; <see cref="GuildRaidAttack.Tier"/> is the API's loop-counting tier, so the
    /// position is the hit's difficulty and set.</remarks>
    public static Func<GuildRaidAttack, string?> BossOf(
        IReadOnlyList<GuildRaidAttack> attacks, GameCatalogRaidBossSeasonView? catalogSeason)
    {
        var bossOf = BossOfEncounter(attacks.Select(Encounter), catalogSeason);
        return attack => bossOf(Encounter(attack));
    }

    /// <summary>As <see cref="BossOf"/>, for a season
    /// whose hits were grouped by encounter.</summary>
    public static Func<GuildRaidEncounter, string?> BossOfEncounter(
        IEnumerable<GuildRaidEncounter> encounters, GameCatalogRaidBossSeasonView? catalogSeason)
    {
        var byPosition = (catalogSeason?.Tiers ?? [])
            .SelectMany(tier => tier.Sets.Select(set => (
                Position: (tier.Tier, set.Set),
                Boss: set.Encounters.FirstOrDefault(encounter =>
                    string.Equals(encounter.EncounterType, BossEncounterType, StringComparison.OrdinalIgnoreCase))?.UnitSetId,
                Encounters: set.Encounters.Select(encounter => encounter.UnitSetId).ToHashSet(StringComparer.Ordinal))))
            .Where(entry => entry.Boss is not null)
            .GroupBy(entry => entry.Position)
            .ToDictionary(group => group.Key, group => (Boss: group.First().Boss!, group.First().Encounters));
        var byHits = encounters
            .Where(encounter => encounter.EncounterType == GuildRaidEncounterType.Boss)
            .GroupBy(encounter => (encounter.Difficulty, encounter.Set))
            .ToDictionary(group => group.Key, group => group.First().UnitSetId);

        return encounter => encounter.EncounterType == GuildRaidEncounterType.Boss
            ? encounter.UnitSetId
            : byHits.TryGetValue((encounter.Difficulty, encounter.Set), out var hit)
                ? hit
                : byPosition.TryGetValue(((int)encounter.Difficulty, encounter.Set), out var set)
                    && set.Encounters.Contains(encounter.UnitSetId)
                    ? set.Boss
                    : null;
    }

    private static GuildRaidEncounter Encounter(GuildRaidAttack attack) =>
        new(attack.Difficulty, attack.Set, attack.EncounterType, attack.UnitSetId);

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
    /// The automatic pick: the main bosses of the <see cref="LoopSets"/> highest sets with a hit whose boss is known,
    /// by difficulty then set, both descending. A guild in the loop gets the loop, a guild below it the highest sets it
    /// fought, and a season with no such hit gets no pair.
    /// </summary>
    /// <param name="bossOf">From <see cref="BossOf"/>, which reads the season's catalog configuration.</param>
    public static IReadOnlyList<GuildRaidBossPick> Automatic(
        IReadOnlyList<GuildRaidAttack> attacks, Func<GuildRaidAttack, string?> bossOf) =>
        Automatic(attacks.Select(attack => (attack.Difficulty, attack.Set, bossOf(attack))));

    /// <summary>The automatic pick from the positions a season's hits were made on, each with its boss.</summary>
    public static IReadOnlyList<GuildRaidBossPick> Automatic(
        IEnumerable<(GuildRaidDifficulty Difficulty, int Set, string? Boss)> positions) =>
        Sorted(positions
            .Where(set => set.Boss is not null)
            .DistinctBy(set => (set.Difficulty, set.Set))
            .OrderByDescending(set => set.Difficulty)
            .ThenByDescending(set => set.Set)
            .Take(LoopSets)
            .Select(set => new GuildRaidBossPick(set.Boss!, set.Difficulty)));

    public static IReadOnlyList<GuildRaidBossPick> Sorted(IEnumerable<GuildRaidBossPick> picks) =>
        [.. picks.Distinct().OrderBy(pick => pick.Difficulty).ThenBy(pick => pick.BossId, StringComparer.Ordinal)];
}
