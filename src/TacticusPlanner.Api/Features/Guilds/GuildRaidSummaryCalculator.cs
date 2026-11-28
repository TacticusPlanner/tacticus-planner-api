using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Api.Features.Guilds;

public enum GuildRaidEncounterFilter
{
    Boss,
    Primes,
    All,
}

public enum GuildRaidDamageFilter
{
    Battle,
    Bomb,
    All,
}

public enum GuildRaidKillsFilter
{
    Include,
    Exclude,
}

/// <summary>Which hits the summary's filtered sections, the PI and the hits read count (spec: guild-raid-performance).</summary>
/// <param name="Bosses">The boss × rarity pairs used, sorted by difficulty and boss id.</param>
/// <param name="Automatic">True when no pair was sent and <paramref name="Bosses"/> is the automatic default.</param>
public sealed record GuildRaidSummaryFilter(
    IReadOnlyList<GuildRaidBossPick> Bosses,
    bool Automatic,
    GuildRaidEncounterFilter Encounters,
    GuildRaidDamageFilter Damage,
    GuildRaidKillsFilter Kills);

public sealed record GuildRaidSeasonRef(int Season, bool Final);

/// <summary>Season-wide, ignoring the filter. A kill is a battle hit that left a main boss at 0 HP.</summary>
public sealed record GuildRaidTotals(long BattleDamage, int BattleHits, int Bombs, int MainBossKills);

/// <param name="Units">Null below WholeGuild for another player's hit with a lineup fewer than three players used.</param>
/// <param name="Player">Null below WholeGuild for another player's hit.</param>
public sealed record GuildRaidTopHit(int Damage, IReadOnlyList<GuildRaidHitUnit>? Units, GuildRaidPlayerRef? Player);

/// <param name="Hits">Null at Own, where only the average is shown.</param>
/// <param name="Players">Null at Own.</param>
/// <param name="MaxDamage">Null at Own.</param>
/// <param name="TopHits">Null at Own.</param>
public sealed record GuildRaidEnemySummary(
    string UnitSetId,
    GuildRaidDifficulty Difficulty,
    GuildRaidEncounterType EncounterType,
    int? Hits,
    int? Players,
    double AverageDamage,
    int? MaxDamage,
    IReadOnlyList<GuildRaidTopHit>? TopHits);

/// <summary>Battle hits per loop on one boss and its primes (encounter indexes 1 and 2).</summary>
/// <param name="UnitSetId">The boss's unit set; null when only its primes were hit.</param>
public sealed record GuildRaidLoopSummary(
    int Loop, string? UnitSetId, GuildRaidDifficulty Difficulty, int Set, int BossHits, int LeftPrimeHits, int RightPrimeHits);

/// <param name="Heroes">The lineup's hero ids, sorted ordinally.</param>
public sealed record GuildRaidCompSummary(
    string UnitSetId,
    GuildRaidDifficulty Difficulty,
    IReadOnlyList<string> Heroes,
    string? MachineOfWar,
    int Hits,
    int Players,
    double AverageDamage);

public sealed record GuildRaidPlayerEnemyFigures(
    string UnitSetId, GuildRaidDifficulty Difficulty, int Hits, double AverageDamage, int MaxDamage, double? Pi);

public sealed record GuildRaidPlayerFigures(
    GuildRaidPlayerRef Player,
    int Hits,
    long Damage,
    double AverageDamage,
    int MaxDamage,
    double? Pi,
    IReadOnlyList<GuildRaidPlayerEnemyFigures> Enemies);

/// <summary>A summary's sections, each null where the caller's level leaves it out.</summary>
public sealed record GuildRaidSummarySections(
    GuildRaidTotals? Totals,
    IReadOnlyList<GuildRaidEnemySummary>? Enemies,
    IReadOnlyList<GuildRaidLoopSummary>? Loops,
    IReadOnlyList<GuildRaidCompSummary>? Comps,
    IReadOnlyList<GuildRaidPlayerFigures>? Players);

/// <summary>
/// Computes a season's summary from its stored hits (spec: guild-raid-performance). Pure: every guild figure is
/// computed from every hit, and only the output is cut to the caller's level, so a Member's PI is measured against
/// the whole guild.
/// </summary>
public static class GuildRaidSummaryCalculator
{
    public const int TopHitCount = 5;
    public const int CompMinimumPlayers = 3;
    private const int LeftPrimeIndex = 1;
    private const int RightPrimeIndex = 2;

    /// <summary>The two highest rarities with a main-boss hit, or every rarity with a hit without one.</summary>
    public static IReadOnlyList<GuildRaidDifficulty> DefaultDifficulties(IEnumerable<GuildRaidAttack> attacks)
    {
        var list = attacks.ToList();
        var boss = list.Where(attack => attack.EncounterType == GuildRaidEncounterType.Boss).Select(attack => attack.Difficulty)
            .Distinct().OrderDescending().Take(2).ToList();
        return [.. (boss.Count > 0 ? boss : list.Select(attack => attack.Difficulty).Distinct()).Order()];
    }

    /// <summary>Whether a hit is in the filter; <paramref name="bossOf"/> names each hit's boss
    /// (<see cref="GuildRaidBosses.BossOf"/>).</summary>
    public static Func<GuildRaidAttack, bool> Matcher(GuildRaidSummaryFilter filter, Func<GuildRaidAttack, string?> bossOf)
    {
        var picks = filter.Bosses.ToHashSet();
        return attack => bossOf(attack) is { } boss
            && picks.Contains(new GuildRaidBossPick(boss, attack.Difficulty))
            && Matches(attack, filter);
    }

    /// <summary>Whether a hit passes the filter's encounters, damage and kills; the boss pick is
    /// <see cref="Matcher"/>'s.</summary>
    public static bool Matches(GuildRaidAttack attack, GuildRaidSummaryFilter filter) =>
        filter.Encounters switch
        {
            GuildRaidEncounterFilter.Boss => attack.EncounterType == GuildRaidEncounterType.Boss,
            GuildRaidEncounterFilter.Primes => attack.EncounterType != GuildRaidEncounterType.Boss,
            _ => true,
        }
        && filter.Damage switch
        {
            GuildRaidDamageFilter.Battle => attack.DamageType == GuildRaidDamageType.Battle,
            GuildRaidDamageFilter.Bomb => attack.DamageType == GuildRaidDamageType.Bomb,
            _ => true,
        }
        && (filter.Kills == GuildRaidKillsFilter.Include || attack.RemainingHp != 0);

    /// <param name="playerOf">The player who made a hit; <see cref="GuildRaidPlayerRef.IsCaller"/> marks the caller.</param>
    public static GuildRaidSummarySections Compute(
        IReadOnlyList<GuildRaidAttack> attacks,
        Func<GuildRaidAttack, GuildRaidPlayerRef> playerOf,
        GuildRaidAccess access,
        GuildRaidSummaryFilter filter,
        Func<GuildRaidAttack, string?> bossOf)
    {
        if (access == GuildRaidAccess.None)
        {
            return new GuildRaidSummarySections(null, null, null, null, null);
        }

        var readsOwn = GuildRaidAccessPolicy.ReadsOwn(access);
        var whole = access == GuildRaidAccess.WholeGuild;
        var filtered = attacks.Where(Matcher(filter, bossOf)).ToList();
        var averages = filtered.GroupBy(EnemyKey).ToDictionary(group => group.Key, group => group.Average(attack => (double)attack.DamageDealt));
        var lineupPlayers = filtered
            .GroupBy(attack => (EnemyKey(attack), Lineup(attack)))
            .ToDictionary(group => group.Key, group => group.Select(attack => playerOf(attack).PlayerId).Distinct().Count());

        bool Visible(GuildRaidAttack attack) => whole || (readsOwn && playerOf(attack).IsCaller);
        bool LineupShown(GuildRaidAttack attack) =>
            Visible(attack) || lineupPlayers[(EnemyKey(attack), Lineup(attack))] >= CompMinimumPlayers;

        var players = filtered
            .Where(attack => whole || (readsOwn && playerOf(attack).IsCaller))
            .GroupBy(attack => playerOf(attack).PlayerId)
            .Select(group => PlayerFigures(playerOf(group.First()), [.. group], averages))
            .OrderByDescending(player => player.Damage)
            .ThenBy(player => player.Player.PlayerId)
            .ToList();

        if (access == GuildRaidAccess.Own)
        {
            // An average compares without revealing who hit what; counts, maxima and top hits are guild totals.
            var averagesOnly = filtered
                .GroupBy(EnemyKey)
                .Select(group => new GuildRaidEnemySummary(
                    group.Key.UnitSetId, group.Key.Difficulty, group.First().EncounterType, null, null, averages[group.Key], null, null))
                .OrderBy(enemy => enemy.Difficulty)
                .ThenBy(enemy => enemy.EncounterType)
                .ThenBy(enemy => enemy.UnitSetId, StringComparer.Ordinal)
                .ToList();
            return new GuildRaidSummarySections(null, averagesOnly, null, null, players);
        }

        var enemies = filtered
            .GroupBy(EnemyKey)
            .Select(group => new GuildRaidEnemySummary(
                group.Key.UnitSetId,
                group.Key.Difficulty,
                group.First().EncounterType,
                group.Count(),
                group.Select(attack => playerOf(attack).PlayerId).Distinct().Count(),
                averages[group.Key],
                group.Max(attack => attack.DamageDealt),
                [.. group.OrderByDescending(attack => attack.DamageDealt).ThenBy(attack => attack.CompletedAt)
                    .Take(TopHitCount)
                    .Select(attack => new GuildRaidTopHit(
                        attack.DamageDealt,
                        LineupShown(attack) ? Units(attack) : null,
                        Visible(attack) ? playerOf(attack) : null))]))
            .OrderBy(enemy => enemy.Difficulty)
            .ThenBy(enemy => enemy.EncounterType)
            .ThenBy(enemy => enemy.UnitSetId, StringComparer.Ordinal)
            .ToList();

        var comps = filtered
            .GroupBy(attack => (Enemy: EnemyKey(attack), Lineup: Lineup(attack)))
            .Where(group => lineupPlayers[group.Key] >= CompMinimumPlayers)
            .Select(group => new GuildRaidCompSummary(
                group.Key.Enemy.UnitSetId,
                group.Key.Enemy.Difficulty,
                Heroes(group.First()),
                MachineOfWar(group.First()),
                group.Count(),
                lineupPlayers[group.Key],
                group.Average(attack => (double)attack.DamageDealt)))
            .OrderBy(comp => comp.Difficulty)
            .ThenBy(comp => comp.UnitSetId, StringComparer.Ordinal)
            .ThenByDescending(comp => comp.AverageDamage)
            .ToList();

        return new GuildRaidSummarySections(Totals(attacks), enemies, Loops(attacks), comps, access == GuildRaidAccess.GuildAggregates ? null : players);
    }

    /// <summary>
    /// V1's loops: Legendary and Mythic hits in completion order, bombs included for the boundary; a new loop starts
    /// when a hit's rarity is lower than the previous hit's, or the same with a lower set.
    /// </summary>
    public static IReadOnlyList<GuildRaidLoopSummary> Loops(IEnumerable<GuildRaidAttack> attacks)
    {
        var ordered = attacks.Where(attack => attack.Difficulty >= GuildRaidDifficulty.Legendary)
            .OrderBy(attack => attack.CompletedAt).ToList();
        var loop = 1;
        GuildRaidAttack? previous = null;
        var counts = new Dictionary<(int Loop, GuildRaidDifficulty Difficulty, int Set), LoopCounts>();
        foreach (var attack in ordered)
        {
            if (previous is not null
                && (attack.Difficulty < previous.Difficulty
                    || (attack.Difficulty == previous.Difficulty && attack.Set < previous.Set)))
            {
                loop++;
            }

            previous = attack;
            var key = (loop, attack.Difficulty, attack.Set);
            if (!counts.TryGetValue(key, out var entry))
            {
                entry = new LoopCounts();
                counts[key] = entry;
            }

            if (attack.EncounterType == GuildRaidEncounterType.Boss)
            {
                entry.BossUnitSetId ??= attack.UnitSetId;
            }

            if (attack.DamageType != GuildRaidDamageType.Battle)
            {
                continue;
            }

            if (attack.EncounterType == GuildRaidEncounterType.Boss)
            {
                entry.Boss++;
            }
            else if (attack.EncounterIndex == LeftPrimeIndex)
            {
                entry.Left++;
            }
            else if (attack.EncounterIndex == RightPrimeIndex)
            {
                entry.Right++;
            }
        }

        return [.. counts
            .OrderBy(pair => pair.Key.Loop).ThenBy(pair => pair.Key.Difficulty).ThenBy(pair => pair.Key.Set)
            .Select(pair => new GuildRaidLoopSummary(
                pair.Key.Loop,
                pair.Value.BossUnitSetId,
                pair.Key.Difficulty,
                pair.Key.Set,
                pair.Value.Boss,
                pair.Value.Left,
                pair.Value.Right))];
    }

    private static GuildRaidTotals Totals(IReadOnlyList<GuildRaidAttack> attacks)
    {
        var battle = attacks.Where(attack => attack.DamageType == GuildRaidDamageType.Battle).ToList();
        return new GuildRaidTotals(
            battle.Sum(attack => (long)attack.DamageDealt),
            battle.Count,
            attacks.Count(attack => attack.DamageType == GuildRaidDamageType.Bomb),
            battle.Count(attack => attack.EncounterType == GuildRaidEncounterType.Boss && attack.RemainingHp == 0));
    }

    private static GuildRaidPlayerFigures PlayerFigures(
        GuildRaidPlayerRef player,
        IReadOnlyList<GuildRaidAttack> hits,
        Dictionary<(string UnitSetId, GuildRaidDifficulty Difficulty), double> averages)
    {
        var enemies = hits.GroupBy(EnemyKey)
            .Select(group => new GuildRaidPlayerEnemyFigures(
                group.Key.UnitSetId,
                group.Key.Difficulty,
                group.Count(),
                group.Average(attack => (double)attack.DamageDealt),
                group.Max(attack => attack.DamageDealt),
                Pi(group, averages)))
            .OrderBy(enemy => enemy.Difficulty)
            .ThenBy(enemy => enemy.UnitSetId, StringComparer.Ordinal)
            .ToList();
        return new GuildRaidPlayerFigures(
            player,
            hits.Count,
            hits.Sum(attack => (long)attack.DamageDealt),
            hits.Average(attack => (double)attack.DamageDealt),
            hits.Max(attack => attack.DamageDealt),
            Pi(hits, averages),
            enemies);
    }

    /// <summary>The mean of the hits' damage over their enemy's guild average; enemies averaging 0 add nothing.</summary>
    private static double? Pi(
        IEnumerable<GuildRaidAttack> hits, Dictionary<(string UnitSetId, GuildRaidDifficulty Difficulty), double> averages)
    {
        var ratios = hits
            .Select(attack => (attack.DamageDealt, Average: averages[EnemyKey(attack)]))
            .Where(entry => entry.Average > 0)
            .Select(entry => entry.DamageDealt / entry.Average)
            .ToList();
        return ratios.Count > 0 ? ratios.Average() : null;
    }

    private static (string UnitSetId, GuildRaidDifficulty Difficulty) EnemyKey(GuildRaidAttack attack) =>
        (attack.UnitSetId, attack.Difficulty);

    private static List<string> Heroes(GuildRaidAttack attack) =>
        [.. attack.Units.Where(unit => unit.Kind == GuildRaidAttackUnitKind.Hero).Select(unit => unit.UnitId).Order(StringComparer.Ordinal)];

    private static string? MachineOfWar(GuildRaidAttack attack) =>
        attack.Units.FirstOrDefault(unit => unit.Kind == GuildRaidAttackUnitKind.MachineOfWar)?.UnitId;

    /// <summary>The sorted hero ids, then the Machine of War id, joined with <c>|</c>.</summary>
    private static string Lineup(GuildRaidAttack attack) =>
        string.Join('|', Heroes(attack).Append(MachineOfWar(attack) ?? string.Empty));

    private static List<GuildRaidHitUnit> Units(GuildRaidAttack attack) =>
        [.. attack.Units.OrderBy(unit => unit.Kind).ThenBy(unit => unit.Position)
            .Select(unit => new GuildRaidHitUnit(unit.UnitId, unit.Kind, unit.Position, unit.Power))];

    private sealed class LoopCounts
    {
        public string? BossUnitSetId { get; set; }

        public int Boss { get; set; }

        public int Left { get; set; }

        public int Right { get; set; }
    }
}
