using TacticusPlanner.Domain.GuildRaids;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Turns a season's hits into its summary rows (spec: guild-raid-season-history): one row per player, enemy position,
/// unit set, damage type, kill flag and team, with the hit count, the damage sum, the highest hit and that hit's units,
/// and the season's loops. Used both to summarise stored hits and to store a loaded season, so the two cannot disagree.
/// </summary>
public static class GuildRaidSeasonSummaryBuilder
{
    /// <param name="bossOf">From <see cref="GuildRaidBosses.BossOf"/> over the whole season.</param>
    /// <remarks>Pure: the rows carry no season id; the caller sets it.</remarks>
    public static IReadOnlyList<GuildRaidSeasonSummaryRow> Build(
        IReadOnlyList<GuildRaidAttack> attacks, Func<GuildRaidAttack, string?> bossOf) =>
        [.. attacks
            .GroupBy(attack => new RowKey(
                Convert.ToHexString(attack.TacticusUserIdHash.Value),
                attack.Difficulty,
                attack.Set,
                attack.EncounterIndex,
                attack.EncounterType,
                attack.UnitSetId,
                attack.DamageType,
                attack.RemainingHp == 0,
                GuildRaidSummaryCalculator.Lineup(attack)))
            .Select(group =>
            {
                var first = group.First();
                // The highest hit, earliest first on a tie, as the top hits of the hits themselves pick it.
                var best = group.OrderByDescending(attack => attack.DamageDealt)
                    .ThenBy(attack => attack.CompletedAt)
                    .ThenBy(attack => attack.Id.Value)
                    .First();
                return new GuildRaidSeasonSummaryRow
                {
                    Id = GuildRaidSeasonSummaryRowId.From(Guid.CreateVersion7()),
                    TacticusUserIdHash = first.TacticusUserIdHash,
                    // One player has one suffix; a hit stored before it was kept has none.
                    TacticusUserIdSuffix = group.Select(attack => attack.TacticusUserIdSuffix)
                        .FirstOrDefault(suffix => suffix is not null),
                    Difficulty = group.Key.Difficulty,
                    Set = group.Key.Set,
                    EncounterIndex = group.Key.EncounterIndex,
                    EncounterType = group.Key.EncounterType,
                    UnitSetId = group.Key.UnitSetId,
                    BossId = bossOf(first),
                    DamageType = group.Key.DamageType,
                    IsKill = group.Key.IsKill,
                    Hits = group.Count(),
                    Damage = group.Sum(attack => (long)attack.DamageDealt),
                    MaxDamage = best.DamageDealt,
                    BestTeam = GuildRaidTeamCode.Encode(best.Units),
                };
            })];

    private readonly record struct RowKey(
        string Player,
        Domain.GuildRaids.Enums.GuildRaidDifficulty Difficulty,
        int Set,
        int EncounterIndex,
        Domain.GuildRaids.Enums.GuildRaidEncounterType EncounterType,
        string UnitSetId,
        Domain.GuildRaids.Enums.GuildRaidDamageType DamageType,
        bool IsKill,
        string Lineup);

    /// <summary>A season's loops from its hits, as a summarised season keeps them.</summary>
    public static IReadOnlyList<GuildRaidSeasonLoop> Loops(IReadOnlyList<GuildRaidAttack> attacks) =>
        [.. GuildRaidSummaryCalculator.Loops(attacks).Select(loop => new GuildRaidSeasonLoop(
            loop.Loop, loop.UnitSetId, loop.Difficulty, loop.Set, loop.BossHits, loop.LeftPrimeHits, loop.RightPrimeHits,
            loop.BossOutcome, loop.LeftPrimeOutcome, loop.RightPrimeOutcome, loop.Bombs, loop.Members,
            loop.BossRemainingHp, loop.BossMaximumHp, loop.FirstHitAt, loop.LastHitAt))];
}
