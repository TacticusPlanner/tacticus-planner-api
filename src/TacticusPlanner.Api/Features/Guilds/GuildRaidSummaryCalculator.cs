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

/// <param name="Detail">Whether its hits, only its summary, or nothing of it is stored (spec: guild-raid-season-history).</param>
/// <param name="StartsAt">When the season starts, from the catalog's season calendar; null when it cannot place seasons.</param>
/// <param name="EndsAt">When its play days end; null with <paramref name="StartsAt"/>.</param>
public sealed record GuildRaidSeasonRef(
    int Season, bool Final, GuildRaidSeasonDetail Detail, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt)
{
    public static GuildRaidSeasonRef Of(
        int season, bool final, GuildRaidSeasonDetail detail, GuildRaidSeasonCalendar? calendar) =>
        new(season, final, detail, calendar?.StartsAt(season), calendar?.EndsAt(season));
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
/// Computes a season's summary from its stored hits, or from its summary rows once it is summarised (specs:
/// guild-raid-performance, guild-raid-season-history). Pure: every guild figure is computed from every hit, and only
/// the output is cut to the caller's level, so a Member's PI is measured against the whole guild.
/// </summary>
/// <remarks>Both entry points accumulate (hits, damage sum, highest hit) per key, a hit being a row of one hit, so the
/// two share every formula. A row also keeps its team and its highest hit's units, so comps and top-hit teams come from
/// either; loops need the hits' order and HP, so a summarised season keeps them as computed.</remarks>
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
        var picked = PickMatcher(filter);
        return attack => picked(bossOf(attack), attack.Difficulty, attack.EncounterType, playerIdOf(attack))
            && Matches(attack, filter);
    }

    /// <summary>Whether a hit is on a picked boss and encounter by a player who is not excluded, whatever the damage
    /// and kills filters: the hits a player row's bombs are counted from.</summary>
    private static Func<string?, GuildRaidDifficulty, GuildRaidEncounterType, Guid, bool> PickMatcher(
        GuildRaidSummaryFilter filter)
    {
        var picks = filter.Bosses.ToHashSet();
        var excluded = filter.ExcludedPlayers.ToHashSet();
        return (boss, difficulty, encounterType, playerId) => boss is not null
            && picks.Contains(new GuildRaidBossPick(boss, difficulty))
            && MatchesEncounters(encounterType, filter)
            && (excluded.Count == 0 || !excluded.Contains(playerId));
    }

    private static bool MatchesEncounters(GuildRaidEncounterType encounterType, GuildRaidSummaryFilter filter) =>
        filter.Encounters switch
        {
            GuildRaidEncounterFilter.Boss => encounterType == GuildRaidEncounterType.Boss,
            GuildRaidEncounterFilter.Primes => encounterType != GuildRaidEncounterType.Boss,
            _ => true,
        };

    /// <summary>Whether a hit passes the filter's encounters, damage and kills; the boss pick and the exclusion are
    /// <see cref="Matcher"/>'s.</summary>
    public static bool Matches(GuildRaidAttack attack, GuildRaidSummaryFilter filter) =>
        Matches(attack.EncounterType, attack.DamageType, attack.RemainingHp == 0, filter);

    private static bool Matches(
        GuildRaidEncounterType encounterType, GuildRaidDamageType damageType, bool isKill, GuildRaidSummaryFilter filter) =>
        MatchesEncounters(encounterType, filter)
        && filter.Damage switch
        {
            GuildRaidDamageFilter.Battle => damageType == GuildRaidDamageType.Battle,
            GuildRaidDamageFilter.Bomb => damageType == GuildRaidDamageType.Bomb,
            _ => true,
        }
        && (filter.Kills == GuildRaidKillsFilter.Include || !isKill);

    /// <summary>A season's summary from its hits.</summary>
    /// <param name="playerOf">The player who made a hit; <see cref="GuildRaidPlayerRef.IsCaller"/> marks the caller.</param>
    /// <param name="privacy">The guild's Raid settings for names and teams below Whole guild;
    /// <see cref="GuildRaidPrivacy.Default"/> when omitted.</param>
    public static GuildRaidSummarySections Compute(
        IReadOnlyList<GuildRaidAttack> attacks,
        Func<GuildRaidAttack, GuildRaidPlayerRef> playerOf,
        GuildRaidAccess access,
        GuildRaidSummaryFilter filter,
        Func<GuildRaidAttack, string?> bossOf,
        GuildRaidPrivacy? privacy = null) =>
        Compute(
            [.. attacks.Select(attack => new Cell(
                playerOf(attack), attack.Difficulty, attack.Set, attack.EncounterIndex, attack.EncounterType,
                attack.UnitSetId, bossOf(attack), attack.DamageType, attack.RemainingHp == 0, 1, attack.DamageDealt,
                attack.DamageDealt, Lineup(attack), attack.Units, attack))],
            Loops(attacks),
            true,
            access,
            filter,
            privacy ?? GuildRaidPrivacy.Default);

    /// <summary>A summarised season's summary from its rows and stored loops: the same figures, comps and top hits with
    /// their teams, and the loops as they were computed (spec: guild-raid-performance, "A summarised season reads its
    /// figures from the summary").</summary>
    /// <param name="playerOf">The player of a row; <see cref="GuildRaidPlayerRef.IsCaller"/> marks the caller.</param>
    /// <param name="loops">The season's stored loops; null when none were kept.</param>
    public static GuildRaidSummarySections Compute(
        IReadOnlyList<GuildRaidSeasonSummaryRow> rows,
        Func<GuildRaidSeasonSummaryRow, GuildRaidPlayerRef> playerOf,
        GuildRaidAccess access,
        GuildRaidSummaryFilter filter,
        IReadOnlyList<GuildRaidSeasonLoop>? loops,
        GuildRaidPrivacy? privacy = null) =>
        Compute(
            [.. rows.Select(row =>
            {
                var units = GuildRaidTeamCode.Decode(row.BestTeam);
                return new Cell(
                    playerOf(row), row.Difficulty, row.Set, row.EncounterIndex, row.EncounterType, row.UnitSetId,
                    row.BossId, row.DamageType, row.IsKill, row.Hits, row.Damage, row.MaxDamage, Lineup(units), units,
                    null);
            })],
            loops?.Select(loop => new GuildRaidLoopSummary(
                loop.Loop, loop.UnitSetId, loop.Difficulty, loop.Set, loop.BossHits, loop.LeftPrimeHits,
                loop.RightPrimeHits, loop.BossOutcome, loop.LeftPrimeOutcome, loop.RightPrimeOutcome, loop.Bombs,
                loop.Members, loop.BossRemainingHp, loop.BossMaximumHp, loop.FirstHitAt, loop.LastHitAt)).ToList(),
            false,
            access,
            filter,
            privacy ?? GuildRaidPrivacy.Default);

    /// <param name="loops">The season's loops: from its hits, or as stored.</param>
    /// <param name="fromHits">Whether <paramref name="cells"/> are hits rather than summary rows.</param>
    private static GuildRaidSummarySections Compute(
        List<Cell> cells,
        IReadOnlyList<GuildRaidLoopSummary>? loops,
        bool fromHits,
        GuildRaidAccess access,
        GuildRaidSummaryFilter filter,
        GuildRaidPrivacy privacy)
    {
        if (access == GuildRaidAccess.None)
        {
            return new GuildRaidSummarySections(null, null, null, null, null, null);
        }

        var readsOwn = GuildRaidAccessPolicy.ReadsOwn(access);
        var whole = access == GuildRaidAccess.WholeGuild;
        var pickMatcher = PickMatcher(filter);
        bool Picked(Cell cell) => pickMatcher(cell.Boss, cell.Difficulty, cell.EncounterType, cell.Player.PlayerId);
        var filtered = cells.Where(cell => Picked(cell) && Matches(cell.EncounterType, cell.DamageType, cell.IsKill, filter))
            .ToList();
        var bombs = cells.Where(cell => cell.DamageType == GuildRaidDamageType.Bomb && Picked(cell))
            .GroupBy(cell => cell.Player.PlayerId)
            .ToDictionary(group => group.Key, group => group.Sum(cell => cell.Hits));
        var averages = filtered.GroupBy(EnemyKey).ToDictionary(group => group.Key, group => Average([.. group]));
        var lineupPlayers = filtered
            .GroupBy(cell => (EnemyKey(cell), cell.Lineup))
            .ToDictionary(group => group.Key, group => group.Select(cell => cell.Player.PlayerId).Distinct().Count());

        bool Visible(Cell cell) => whole || (readsOwn && cell.Player.IsCaller);
        // Names need a confirmed claim: GuildAggregates (an unconfirmed claim) gets aggregates only.
        bool Named(Cell cell) => Visible(cell) || (privacy.ShowNames && access != GuildRaidAccess.GuildAggregates);
        bool LineupShown(Cell cell) =>
            Visible(cell) || lineupPlayers[(EnemyKey(cell), cell.Lineup)] >= privacy.TeamMinimumPlayers;

        var players = filtered
            .Where(Visible)
            .GroupBy(cell => cell.Player.PlayerId)
            .Select(group => PlayerFigures(group.First().Player, [.. group], bombs.GetValueOrDefault(group.Key), averages))
            .OrderByDescending(player => player.Damage)
            .ThenBy(player => player.Player.PlayerId)
            .ToList();

        // An average compares without revealing who hit what; at Own, counts, maxima and top hits (guild totals) stay out.
        var averageOnly = access == GuildRaidAccess.Own;
        GuildRaidOverall Figures(IReadOnlyCollection<Cell> group) => averageOnly
            ? new GuildRaidOverall(null, null, Average(group), null, null)
            : new GuildRaidOverall(
                group.Sum(cell => cell.Hits),
                group.Select(cell => cell.Player.PlayerId).Distinct().Count(),
                Average(group),
                group.Max(cell => cell.MaxDamage),
                [.. TopHits(group, fromHits)
                    .Select(cell => new GuildRaidTopHit(
                        cell.MaxDamage,
                        LineupShown(cell) ? Units(cell.Units) : null,
                        Named(cell) ? cell.Player : null))]);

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
                    first.Boss ?? first.UnitSetId,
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
                .GroupBy(cell => (Enemy: EnemyKey(cell), Lineup: cell.Lineup))
                .Where(group => lineupPlayers[group.Key] >= privacy.TeamMinimumPlayers)
                .Select(group => new GuildRaidCompSummary(
                    group.First().UnitSetId,
                    group.Key.Enemy.Difficulty,
                    group.Key.Enemy.Set,
                    group.Key.Enemy.EncounterIndex,
                    Heroes(group.First().Units),
                    MachineOfWar(group.First().Units),
                    group.Sum(cell => cell.Hits),
                    lineupPlayers[group.Key],
                    Average([.. group])))
                .OrderBy(comp => comp.Difficulty)
                .ThenBy(comp => comp.Set)
                .ThenBy(comp => comp.EncounterIndex)
                .ThenByDescending(comp => comp.AverageDamage)
                .ToList();

        return new GuildRaidSummarySections(
            Totals(cells),
            overall,
            enemies,
            loops,
            comps,
            access == GuildRaidAccess.GuildAggregates ? null : players);
    }

    /// <summary>The highest hits of a group: from hits, the <see cref="TopHitCount"/> highest, earliest first on a tie;
    /// from rows, each player's highest, so one player appears once.</summary>
    private static IEnumerable<Cell> TopHits(IEnumerable<Cell> group, bool fromHits) =>
        fromHits
            ? group.OrderByDescending(cell => cell.MaxDamage)
                .ThenBy(cell => cell.Attack!.CompletedAt)
                .ThenBy(cell => cell.Attack!.Id.Value)
                .Take(TopHitCount)
            : group.GroupBy(cell => cell.Player.PlayerId)
                .Select(player => player.MaxBy(cell => cell.MaxDamage)!)
                .OrderByDescending(cell => cell.MaxDamage)
                .ThenBy(cell => cell.Player.PlayerId)
                .Take(TopHitCount);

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

    private static GuildRaidTotals Totals(IReadOnlyList<Cell> cells)
    {
        var battle = cells.Where(cell => cell.DamageType == GuildRaidDamageType.Battle).ToList();
        return new GuildRaidTotals(
            battle.Sum(cell => cell.Damage),
            battle.Sum(cell => cell.Hits),
            cells.Where(cell => cell.DamageType == GuildRaidDamageType.Bomb).Sum(cell => cell.Hits),
            battle.Where(cell => cell.EncounterType == GuildRaidEncounterType.Boss && cell.IsKill).Sum(cell => cell.Hits));
    }

    private static GuildRaidPlayerFigures PlayerFigures(
        GuildRaidPlayerRef player,
        IReadOnlyList<Cell> cells,
        int bombs,
        Dictionary<EnemyPosition, double> averages)
    {
        var enemies = cells.GroupBy(EnemyKey)
            .Select(group => new GuildRaidPlayerEnemyFigures(
                group.First().UnitSetId,
                group.Key.Difficulty,
                group.Key.Set,
                group.Key.EncounterIndex,
                group.Sum(cell => cell.Hits),
                Average([.. group]),
                group.Max(cell => cell.MaxDamage),
                Pi(group, averages)))
            .OrderBy(enemy => enemy.Difficulty)
            .ThenBy(enemy => enemy.Set)
            .ThenBy(enemy => enemy.EncounterIndex)
            .ToList();
        return new GuildRaidPlayerFigures(
            player,
            cells.Sum(cell => cell.Hits),
            bombs,
            cells.Sum(cell => cell.Damage),
            Average(cells),
            cells.Max(cell => cell.MaxDamage),
            Pi(cells, averages),
            enemies);
    }

    /// <summary>The mean damage per hit.</summary>
    private static double Average(IReadOnlyCollection<Cell> cells) =>
        (double)cells.Sum(cell => cell.Damage) / cells.Sum(cell => cell.Hits);

    /// <summary>The mean of the hits' damage over their enemy's guild average: Σ damage ÷ average over Σ hits, which
    /// for single hits is the mean of the per-hit ratios. Enemies averaging 0 add nothing.</summary>
    private static double? Pi(IEnumerable<Cell> cells, Dictionary<EnemyPosition, double> averages)
    {
        var ratio = 0.0;
        var hits = 0;
        foreach (var cell in cells)
        {
            var average = averages[EnemyKey(cell)];
            if (average > 0)
            {
                ratio += cell.Damage / average;
                hits += cell.Hits;
            }
        }

        return hits > 0 ? ratio / hits : null;
    }

    /// <summary>An enemy is a position, so two slots with the same unit (two Menhir primes) stay two enemies.</summary>
    private static EnemyPosition EnemyKey(Cell cell) => new(cell.Difficulty, cell.Set, cell.EncounterIndex);

    /// <summary>One hit, or one summary row: the hits of one player on one enemy, damage type, kill flag and team.</summary>
    /// <param name="Lineup">The team (see <see cref="Lineup(GuildRaidAttack)"/>).</param>
    /// <param name="Units">The units of the cell's highest hit.</param>
    /// <param name="Attack">The hit, when the cell is one; null for a summary row.</param>
    private sealed record Cell(
        GuildRaidPlayerRef Player,
        GuildRaidDifficulty Difficulty,
        int Set,
        int EncounterIndex,
        GuildRaidEncounterType EncounterType,
        string UnitSetId,
        string? Boss,
        GuildRaidDamageType DamageType,
        bool IsKill,
        int Hits,
        long Damage,
        int MaxDamage,
        string Lineup,
        IReadOnlyList<GuildRaidAttackUnit> Units,
        GuildRaidAttack? Attack);

    private readonly record struct EnemyPosition(GuildRaidDifficulty Difficulty, int Set, int EncounterIndex);

    private static List<string> Heroes(IEnumerable<GuildRaidAttackUnit> units) =>
        [.. units.Where(unit => unit.Kind == GuildRaidAttackUnitKind.Hero).Select(unit => unit.UnitId).Order(StringComparer.Ordinal)];

    private static string? MachineOfWar(IEnumerable<GuildRaidAttackUnit> units) =>
        units.FirstOrDefault(unit => unit.Kind == GuildRaidAttackUnitKind.MachineOfWar)?.UnitId;

    /// <summary>A hit's team: the sorted hero ids, then the Machine of War id, joined with <c>|</c>. An id's <c>|</c>
    /// and <c>%</c> are written <c>%7C</c> and <c>%25</c>, so two different teams never share a key: summarising groups
    /// by it and deletes the hits.</summary>
    public static string Lineup(GuildRaidAttack attack) => Lineup(attack.Units);

    /// <summary>A set of units' team, as <see cref="Lineup(GuildRaidAttack)"/>.</summary>
    public static string Lineup(IReadOnlyCollection<GuildRaidAttackUnit> units) =>
        string.Join('|', Heroes(units).Append(MachineOfWar(units) ?? string.Empty).Select(EscapeLineupId));

    private static string EscapeLineupId(string unitId) =>
        unitId.Replace("%", "%25", StringComparison.Ordinal).Replace("|", "%7C", StringComparison.Ordinal);

    private static List<GuildRaidHitUnit> Units(IEnumerable<GuildRaidAttackUnit> units) =>
        [.. units.OrderBy(unit => unit.Kind).ThenBy(unit => unit.Position)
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
