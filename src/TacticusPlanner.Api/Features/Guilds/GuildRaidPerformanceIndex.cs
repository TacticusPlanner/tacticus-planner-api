using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>An enemy is a position, so two slots with the same unit (two Menhir primes) stay two enemies.</summary>
public readonly record struct GuildRaidEnemyPosition(GuildRaidDifficulty Difficulty, int Set, int EncounterIndex);

/// <summary>Hits on one enemy, accumulated: a single hit, or any group of them.</summary>
public readonly record struct GuildRaidEnemyDamage(GuildRaidEnemyPosition Enemy, int Hits, long Damage);

/// <summary>
/// The performance index (spec: guild-raid-performance): the mean over a player's hits of damage ÷ the enemy's guild
/// average. The one place it is computed, so the summary and the history cannot differ.
/// </summary>
public static class GuildRaidPerformanceIndex
{
    // Equal ratios can differ in a double's last digits, depending on how many hits they were summed over. Rounded, they
    // compare equal, so tied players share a rank.
    private const int Digits = 12;

    /// <summary>Each enemy's mean damage per hit over <paramref name="guild"/>, the whole guild's hits in the filter.</summary>
    public static IReadOnlyDictionary<GuildRaidEnemyPosition, double> Averages(IEnumerable<GuildRaidEnemyDamage> guild) =>
        PerEnemy(guild).ToDictionary(entry => entry.Enemy, entry => (double)entry.Damage / entry.Hits);

    /// <summary>Σ damage ÷ enemy average over Σ hits, which equals the mean of the per-hit ratios. Enemies averaging 0
    /// add nothing; null when no other hit is left.</summary>
    public static double? Of(
        IEnumerable<GuildRaidEnemyDamage> player, IReadOnlyDictionary<GuildRaidEnemyPosition, double> averages)
    {
        var ratios = 0.0;
        var hits = 0;
        foreach (var entry in PerEnemy(player))
        {
            var average = averages[entry.Enemy];
            if (average > 0)
            {
                ratios += entry.Damage / average;
                hits += entry.Hits;
            }
        }

        return hits > 0 ? Math.Round(ratios / hits, Digits) : null;
    }

    // In a fixed order, so the same hits give the same double however they were grouped or read: ranks compare them.
    private static IEnumerable<GuildRaidEnemyDamage> PerEnemy(IEnumerable<GuildRaidEnemyDamage> figures) =>
        figures.GroupBy(entry => entry.Enemy)
            .Select(group => new GuildRaidEnemyDamage(
                group.Key, group.Sum(entry => entry.Hits), group.Sum(entry => entry.Damage)))
            .OrderBy(entry => entry.Enemy.Difficulty)
            .ThenBy(entry => entry.Enemy.Set)
            .ThenBy(entry => entry.Enemy.EncounterIndex);
}
