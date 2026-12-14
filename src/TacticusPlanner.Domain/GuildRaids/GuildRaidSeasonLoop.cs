using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>One loop of one boss of a summarised season, kept as its hits gave it (spec: guild-raid-season-history,
/// "A summary keeps what the season's figures need"). Loops ignore every filter, so they are stored as computed.</summary>
public sealed record GuildRaidSeasonLoop(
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
