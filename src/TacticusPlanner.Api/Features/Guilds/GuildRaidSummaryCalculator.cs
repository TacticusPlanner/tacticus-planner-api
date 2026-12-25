using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>Which hits the summary's filtered sections, the PI and the hits read count (spec: guild-raid-performance).</summary>
/// <param name="Bosses">The boss × rarity pairs used, sorted by difficulty and boss id.</param>
/// <param name="Automatic">True when no pair was sent and <paramref name="Bosses"/> is the automatic default.</param>
/// <param name="ExcludedPlayers">Guild player ids whose hits are left out of the filter, distinct and sorted; empty
/// when none was sent. Only a WholeGuild caller may send any.</param>
public sealed record GuildRaidSummaryFilter(
    IReadOnlyList<GuildRaidBossPick> Bosses,
    bool Automatic,
    GuildRaidEncounterFilter Encounters,
    GuildRaidDamageFilter Damage,
    GuildRaidKillsFilter Kills,
    IReadOnlyList<Guid> ExcludedPlayers);

/// <param name="StartsAt">When the season starts, from the catalog's season calendar; null when it cannot place seasons.</param>
/// <param name="EndsAt">When its play days end; null with <paramref name="StartsAt"/>.</param>
public sealed record GuildRaidSeasonRef(int Season, bool Final, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt)
{
    public static GuildRaidSeasonRef Of(int season, bool final, GuildRaidSeasonCalendar? calendar) =>
        new(season, final, calendar?.StartsAt(season), calendar?.EndsAt(season));
}

/// <summary>Season-wide, ignoring the filter. A kill is a battle hit that left a main boss at 0 HP.</summary>
public sealed record GuildRaidTotals(long BattleDamage, int BattleHits, int Bombs, int MainBossKills);

/// <param name="Units">Null below WholeGuild for another player's hit with a lineup fewer players used on the enemy than
/// the guild's team minimum (<see cref="GuildRaidPrivacy.TeamMinimumPlayers"/>, default 3).</param>
/// <param name="Player">Null below WholeGuild for another player's hit, unless the guild shows names
/// (<see cref="GuildRaidPrivacy.ShowNames"/>) and the caller's claim is confirmed.</param>
public sealed record GuildRaidTopHit(int Damage, IReadOnlyList<GuildRaidHitUnit>? Units, GuildRaidPlayerRef? Player);

/// <summary>The figures of every hit in the filter (the Damage tab's "All encounters").</summary>
/// <param name="Hits">Null at Own, where only the average is shown.</param>
/// <param name="Players">Null at Own.</param>
/// <param name="AverageDamage">The mean damage of every hit in the filter.</param>
/// <param name="MaxDamage">Null at Own.</param>
/// <param name="TopHits">Null at Own.</param>
public sealed record GuildRaidOverall(
    int? Hits, int? Players, double AverageDamage, int? MaxDamage, IReadOnlyList<GuildRaidTopHit>? TopHits);

/// <param name="BossId">The boss of the encounter's set; the encounter's own unit set for a main boss.</param>
/// <param name="Set">The encounter's set at this difficulty; with <paramref name="EncounterIndex"/> it is the enemy's
/// position.</param>
/// <param name="EncounterIndex">0 boss, 1 left prime, 2 right prime.</param>
/// <param name="Hits">Null at Own, where only the average is shown.</param>
/// <param name="Players">Null at Own.</param>
/// <param name="MaxDamage">Null at Own.</param>
/// <param name="TopHits">Null at Own.</param>
public sealed record GuildRaidEnemySummary(
    string UnitSetId,
    GuildRaidDifficulty Difficulty,
    GuildRaidEncounterType EncounterType,
    string BossId,
    int Set,
    int EncounterIndex,
    int? Hits,
    int? Players,
    double AverageDamage,
    int? MaxDamage,
    IReadOnlyList<GuildRaidTopHit>? TopHits);

/// <summary>What happened to one encounter in a loop (spec: guild-raid-performance).</summary>
public enum GuildRaidLoopOutcome
{
    /// <summary>A hit, battle or bomb, left it at 0 HP.</summary>
    Killed,

    /// <summary>It has hits, none of them a kill.</summary>
    Alive,

    /// <summary>A prime with no hits while the loop's boss has one.</summary>
    Skipped,

    /// <summary>No hits, and (for a prime) none on the boss either.</summary>
    NotStarted,
}

/// <summary>One loop of one boss: battle hits (tokens) on the boss and its primes (encounter indexes 1 and 2), and
/// what happened there.</summary>
/// <param name="UnitSetId">The boss's unit set; null when only its primes were hit.</param>
/// <param name="Bombs">Bomb hits on the three encounters; bombs spend no token.</param>
/// <param name="Members">Distinct players with any hit on the three encounters.</param>
/// <param name="BossRemainingHp">The lowest remaining HP a hit on the boss reported; null without one.</param>
/// <param name="BossMaximumHp">The highest maximum HP a hit on the boss reported; null without one.</param>
/// <param name="FirstHitAt">Completion time of the loop row's earliest hit, battle or bomb.</param>
/// <param name="LastHitAt">Completion time of the loop row's latest hit, battle or bomb.</param>
public sealed record GuildRaidLoopSummary(
    int Loop,
    string? UnitSetId,
    GuildRaidDifficulty Difficulty,
    int Set,
    int BossHits,
    int LeftPrimeHits,
    int RightPrimeHits,
    GuildRaidLoopOutcome BossOutcome,
    GuildRaidLoopOutcome LeftPrimeOutcome,
    GuildRaidLoopOutcome RightPrimeOutcome,
    int Bombs,
    int Members,
    int? BossRemainingHp,
    int? BossMaximumHp,
    DateTimeOffset FirstHitAt,
    DateTimeOffset LastHitAt);

/// <param name="Set">With <paramref name="EncounterIndex"/>, the enemy's position (see <see cref="GuildRaidEnemySummary"/>).</param>
/// <param name="EncounterIndex">0 boss, 1 left prime, 2 right prime.</param>
/// <param name="Heroes">The lineup's hero ids, sorted ordinally.</param>
public sealed record GuildRaidCompSummary(
    string UnitSetId,
    GuildRaidDifficulty Difficulty,
    int Set,
    int EncounterIndex,
    IReadOnlyList<string> Heroes,
    string? MachineOfWar,
    int Hits,
    int Players,
    double AverageDamage);

/// <param name="Set">With <paramref name="EncounterIndex"/>, the enemy's position (see <see cref="GuildRaidEnemySummary"/>).</param>
/// <param name="EncounterIndex">0 boss, 1 left prime, 2 right prime.</param>
public sealed record GuildRaidPlayerEnemyFigures(
    string UnitSetId,
    GuildRaidDifficulty Difficulty,
    int Set,
    int EncounterIndex,
    int Hits,
    double AverageDamage,
    int MaxDamage,
    double? Pi);

/// <param name="Bombs">The player's bomb hits on the picked bosses and encounters, whatever the damage and kills
/// filters.</param>
public sealed record GuildRaidPlayerFigures(
    GuildRaidPlayerRef Player,
    int Hits,
    int Bombs,
    long Damage,
    double AverageDamage,
    int MaxDamage,
    double? Pi,
    IReadOnlyList<GuildRaidPlayerEnemyFigures> Enemies);

/// <summary>A summary's sections, each null where the caller's level leaves it out.</summary>
public sealed record GuildRaidSummarySections(
    GuildRaidTotals? Totals,
    GuildRaidOverall? Overall,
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
    private const int LeftPrimeIndex = 1;
    private const int RightPrimeIndex = 2;

    /// <summary>Whether a hit is in the filter; <paramref name="bossOf"/> names each hit's boss
    /// (<see cref="GuildRaidBosses.BossOf"/>) and <paramref name="playerIdOf"/> its player, for the exclusion.</summary>
    public static Func<GuildRaidAttack, bool> Matcher(
        GuildRaidSummaryFilter filter, Func<GuildRaidAttack, string?> bossOf, Func<GuildRaidAttack, Guid> playerIdOf)
    {
        var picked = PickMatcher(filter, bossOf, playerIdOf);
        return attack => picked(attack) && Matches(attack, filter);
    }

    /// <summary>Whether a hit is on a picked boss and encounter by a player who is not excluded, whatever the damage
    /// and kills filters: the hits a player row's bombs are counted from.</summary>
    private static Func<GuildRaidAttack, bool> PickMatcher(
        GuildRaidSummaryFilter filter, Func<GuildRaidAttack, string?> bossOf, Func<GuildRaidAttack, Guid> playerIdOf)
    {
        var picks = filter.Bosses.ToHashSet();
        var excluded = filter.ExcludedPlayers.ToHashSet();
        return attack => bossOf(attack) is { } boss
            && picks.Contains(new GuildRaidBossPick(boss, attack.Difficulty))
            && MatchesEncounters(attack, filter)
            && (excluded.Count == 0 || !excluded.Contains(playerIdOf(attack)));
    }

    private static bool MatchesEncounters(GuildRaidAttack attack, GuildRaidSummaryFilter filter) =>
        filter.Encounters switch
        {
            GuildRaidEncounterFilter.Boss => attack.EncounterType == GuildRaidEncounterType.Boss,
            GuildRaidEncounterFilter.Primes => attack.EncounterType != GuildRaidEncounterType.Boss,
            _ => true,
        };

    /// <summary>Whether a hit passes the filter's encounters, damage and kills; the boss pick and the exclusion are
    /// <see cref="Matcher"/>'s.</summary>
    public static bool Matches(GuildRaidAttack attack, GuildRaidSummaryFilter filter) =>
        MatchesEncounters(attack, filter)
        && filter.Damage switch
        {
            GuildRaidDamageFilter.Battle => attack.DamageType == GuildRaidDamageType.Battle,
            GuildRaidDamageFilter.Bomb => attack.DamageType == GuildRaidDamageType.Bomb,
            _ => true,
        }
        && (filter.Kills == GuildRaidKillsFilter.Include || attack.RemainingHp != 0);

    /// <param name="playerOf">The player who made a hit; <see cref="GuildRaidPlayerRef.IsCaller"/> marks the caller.</param>
    /// <param name="privacy">The guild's Raid settings for names and teams below Whole guild;
    /// <see cref="GuildRaidPrivacy.Default"/> when omitted.</param>
    public static GuildRaidSummarySections Compute(
        IReadOnlyList<GuildRaidAttack> attacks,
        Func<GuildRaidAttack, GuildRaidPlayerRef> playerOf,
        GuildRaidAccess access,
        GuildRaidSummaryFilter filter,
        Func<GuildRaidAttack, string?> bossOf,
        GuildRaidPrivacy? privacy = null)
    {
        privacy ??= GuildRaidPrivacy.Default;
        if (access == GuildRaidAccess.None)
        {
            return new GuildRaidSummarySections(null, null, null, null, null, null);
        }

        var readsOwn = GuildRaidAccessPolicy.ReadsOwn(access);
        var whole = access == GuildRaidAccess.WholeGuild;
        Guid PlayerIdOf(GuildRaidAttack attack) => playerOf(attack).PlayerId;
        var filtered = attacks.Where(Matcher(filter, bossOf, PlayerIdOf)).ToList();
        var bombs = attacks.Where(attack => attack.DamageType == GuildRaidDamageType.Bomb)
            .Where(PickMatcher(filter, bossOf, PlayerIdOf))
            .CountBy(PlayerIdOf)
            .ToDictionary();
        var averages = filtered.GroupBy(EnemyKey).ToDictionary(group => group.Key, group => group.Average(attack => (double)attack.DamageDealt));
        var lineupPlayers = filtered
            .GroupBy(attack => (EnemyKey(attack), Lineup(attack)))
            .ToDictionary(group => group.Key, group => group.Select(attack => playerOf(attack).PlayerId).Distinct().Count());

        bool Visible(GuildRaidAttack attack) => whole || (readsOwn && playerOf(attack).IsCaller);
        // Names need a confirmed claim: GuildAggregates (an unconfirmed claim) gets aggregates only.
        bool Named(GuildRaidAttack attack) =>
            Visible(attack) || (privacy.ShowNames && access != GuildRaidAccess.GuildAggregates);
        bool LineupShown(GuildRaidAttack attack) =>
            Visible(attack) || lineupPlayers[(EnemyKey(attack), Lineup(attack))] >= privacy.TeamMinimumPlayers;

        var players = filtered
            .Where(attack => whole || (readsOwn && playerOf(attack).IsCaller))
            .GroupBy(attack => playerOf(attack).PlayerId)
            .Select(group => PlayerFigures(playerOf(group.First()), [.. group], bombs.GetValueOrDefault(group.Key), averages))
            .OrderByDescending(player => player.Damage)
            .ThenBy(player => player.Player.PlayerId)
            .ToList();

        // An average compares without revealing who hit what; at Own, counts, maxima and top hits (guild totals) stay out.
        var averageOnly = access == GuildRaidAccess.Own;
        GuildRaidOverall Figures(IReadOnlyCollection<GuildRaidAttack> hits) => averageOnly
            ? new GuildRaidOverall(null, null, hits.Average(attack => (double)attack.DamageDealt), null, null)
            : new GuildRaidOverall(
                hits.Count,
                hits.Select(attack => playerOf(attack).PlayerId).Distinct().Count(),
                hits.Average(attack => (double)attack.DamageDealt),
                hits.Max(attack => attack.DamageDealt),
                [.. hits.OrderByDescending(attack => attack.DamageDealt).ThenBy(attack => attack.CompletedAt)
                    .ThenBy(attack => attack.Id.Value)
                    .Take(TopHitCount)
                    .Select(attack => new GuildRaidTopHit(
                        attack.DamageDealt,
                        LineupShown(attack) ? Units(attack) : null,
                        Named(attack) ? playerOf(attack) : null))]);

        var enemies = filtered
            .GroupBy(EnemyKey)
            .Select(group =>
            {
                var first = group.First();
                var figures = Figures([.. group]);
                return new GuildRaidEnemySummary(
                    first.UnitSetId,
                    group.Key.Difficulty,
                    first.EncounterType,
                    bossOf(first) ?? first.UnitSetId,
                    group.Key.Set,
                    group.Key.EncounterIndex,
                    figures.Hits,
                    figures.Players,
                    figures.AverageDamage,
                    figures.MaxDamage,
                    figures.TopHits);
            })
            .OrderBy(enemy => enemy.Difficulty)
            .ThenBy(enemy => enemy.Set)
            .ThenBy(enemy => enemy.EncounterIndex)
            .ThenBy(enemy => enemy.UnitSetId, StringComparer.Ordinal)
            .ToList();
        var overall = filtered.Count > 0 ? Figures(filtered) : null;

        if (averageOnly)
        {
            return new GuildRaidSummarySections(null, overall, enemies, null, null, players);
        }

        var comps = filtered
            .GroupBy(attack => (Enemy: EnemyKey(attack), Lineup: Lineup(attack)))
            .Where(group => lineupPlayers[group.Key] >= privacy.TeamMinimumPlayers)
            .Select(group => new GuildRaidCompSummary(
                group.First().UnitSetId,
                group.Key.Enemy.Difficulty,
                group.Key.Enemy.Set,
                group.Key.Enemy.EncounterIndex,
                Heroes(group.First()),
                MachineOfWar(group.First()),
                group.Count(),
                lineupPlayers[group.Key],
                group.Average(attack => (double)attack.DamageDealt)))
            .OrderBy(comp => comp.Difficulty)
            .ThenBy(comp => comp.Set)
            .ThenBy(comp => comp.EncounterIndex)
            .ThenByDescending(comp => comp.AverageDamage)
            .ToList();

        return new GuildRaidSummarySections(Totals(attacks), overall, enemies, Loops(attacks), comps, access == GuildRaidAccess.GuildAggregates ? null : players);
    }

    /// <summary>
    /// V1's loops: Legendary and Mythic hits in completion order, bombs included for the boundary; a new loop starts
    /// when a hit's rarity is lower than the previous hit's, or the same with a lower set. Hits that finished in the same
    /// second go in hit id order, so two reads of the same hits give the same loops.
    /// </summary>
    public static IReadOnlyList<GuildRaidLoopSummary> Loops(IEnumerable<GuildRaidAttack> attacks)
    {
        var ordered = attacks.Where(attack => attack.Difficulty >= GuildRaidDifficulty.Legendary)
            .OrderBy(attack => attack.CompletedAt).ThenBy(attack => attack.Id.Value).ToList();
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
            if (!LoopCounts.Tracks(attack))
            {
                continue;
            }

            var key = (loop, attack.Difficulty, attack.Set);
            if (!counts.TryGetValue(key, out var entry))
            {
                entry = new LoopCounts();
                counts[key] = entry;
            }

            entry.Record(attack);
        }

        return [.. counts
            .OrderBy(pair => pair.Key.Loop).ThenBy(pair => pair.Key.Difficulty).ThenBy(pair => pair.Key.Set)
            .Select(pair => pair.Value.ToSummary(pair.Key.Loop, pair.Key.Difficulty, pair.Key.Set))];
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
        int bombs,
        Dictionary<EnemyPosition, double> averages)
    {
        var enemies = hits.GroupBy(EnemyKey)
            .Select(group => new GuildRaidPlayerEnemyFigures(
                group.First().UnitSetId,
                group.Key.Difficulty,
                group.Key.Set,
                group.Key.EncounterIndex,
                group.Count(),
                group.Average(attack => (double)attack.DamageDealt),
                group.Max(attack => attack.DamageDealt),
                Pi(group, averages)))
            .OrderBy(enemy => enemy.Difficulty)
            .ThenBy(enemy => enemy.Set)
            .ThenBy(enemy => enemy.EncounterIndex)
            .ToList();
        return new GuildRaidPlayerFigures(
            player,
            hits.Count,
            bombs,
            hits.Sum(attack => (long)attack.DamageDealt),
            hits.Average(attack => (double)attack.DamageDealt),
            hits.Max(attack => attack.DamageDealt),
            Pi(hits, averages),
            enemies);
    }

    /// <summary>The mean of the hits' damage over their enemy's guild average; enemies averaging 0 add nothing.</summary>
    private static double? Pi(
        IEnumerable<GuildRaidAttack> hits, Dictionary<EnemyPosition, double> averages)
    {
        var ratios = hits
            .Select(attack => (attack.DamageDealt, Average: averages[EnemyKey(attack)]))
            .Where(entry => entry.Average > 0)
            .Select(entry => entry.DamageDealt / entry.Average)
            .ToList();
        return ratios.Count > 0 ? ratios.Average() : null;
    }

    /// <summary>An enemy is a position, so two slots with the same unit (two Menhir primes) stay two enemies.</summary>
    private static EnemyPosition EnemyKey(GuildRaidAttack attack) =>
        new(attack.Difficulty, attack.Set, attack.EncounterIndex);

    private readonly record struct EnemyPosition(GuildRaidDifficulty Difficulty, int Set, int EncounterIndex);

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

    /// <summary>One loop row's running figures; outcomes are resolved in <see cref="ToSummary"/>, because a prime's
    /// <see cref="GuildRaidLoopOutcome.Skipped"/> depends on the boss's hits.</summary>
    private sealed class LoopCounts
    {
        private readonly EncounterState boss = new();
        private readonly EncounterState left = new();
        private readonly EncounterState right = new();
        private readonly HashSet<string> members = new(StringComparer.Ordinal);
        private string? bossUnitSetId;
        private int bombs;
        private int? bossRemainingHp;
        private int? bossMaximumHp;
        private DateTimeOffset firstHitAt = DateTimeOffset.MaxValue;
        private DateTimeOffset lastHitAt = DateTimeOffset.MinValue;

        /// <summary>Whether a hit is on the boss or one of its two primes: only those make a loop row.</summary>
        public static bool Tracks(GuildRaidAttack attack) =>
            attack.EncounterType == GuildRaidEncounterType.Boss
            || attack.EncounterIndex is LeftPrimeIndex or RightPrimeIndex;

        public void Record(GuildRaidAttack attack)
        {
            var isBoss = attack.EncounterType == GuildRaidEncounterType.Boss;
            var encounter = isBoss
                ? boss
                : attack.EncounterIndex switch
                {
                    LeftPrimeIndex => left,
                    RightPrimeIndex => right,
                    _ => null,
                };
            if (encounter is null)
            {
                return;
            }

            members.Add(GuildClaimEvaluator.Key(attack.TacticusUserIdHash));
            firstHitAt = attack.CompletedAt < firstHitAt ? attack.CompletedAt : firstHitAt;
            lastHitAt = attack.CompletedAt > lastHitAt ? attack.CompletedAt : lastHitAt;
            encounter.Hit = true;
            encounter.Killed |= attack.RemainingHp == 0;
            if (attack.DamageType == GuildRaidDamageType.Battle)
            {
                encounter.Tokens++;
            }
            else if (attack.DamageType == GuildRaidDamageType.Bomb)
            {
                bombs++;
            }

            if (isBoss)
            {
                bossUnitSetId ??= attack.UnitSetId;
                bossRemainingHp = Math.Min(bossRemainingHp ?? int.MaxValue, attack.RemainingHp);
                bossMaximumHp = Math.Max(bossMaximumHp ?? 0, attack.MaximumHp);
            }
        }

        public GuildRaidLoopSummary ToSummary(int loop, GuildRaidDifficulty difficulty, int set) => new(
            loop,
            bossUnitSetId,
            difficulty,
            set,
            boss.Tokens,
            left.Tokens,
            right.Tokens,
            Outcome(boss, isPrime: false),
            Outcome(left, isPrime: true),
            Outcome(right, isPrime: true),
            bombs,
            members.Count,
            bossRemainingHp,
            bossMaximumHp,
            firstHitAt,
            lastHitAt);

        private GuildRaidLoopOutcome Outcome(EncounterState encounter, bool isPrime) =>
            encounter.Killed ? GuildRaidLoopOutcome.Killed
            : encounter.Hit ? GuildRaidLoopOutcome.Alive
            : isPrime && boss.Hit ? GuildRaidLoopOutcome.Skipped
            : GuildRaidLoopOutcome.NotStarted;

        private sealed class EncounterState
        {
            public bool Hit { get; set; }

            public bool Killed { get; set; }

            public int Tokens { get; set; }
        }
    }
}
