using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Api.Features.Guilds;

public sealed record GuildRaidStatusResponse(
    GuildRaidObservationState State,
    DateTimeOffset ObservedAt,
    GuildRaidFreshness Freshness,
    DateTimeOffset LastGuildSyncSucceededAt,
    GuildRaidSeasonStatusResponse? Season);

/// <param name="LastDefeated">The main boss killed last this season; null while none was.</param>
public sealed record GuildRaidSeasonStatusResponse(
    int SeasonNumber,
    string SeasonConfigId,
    DateTimeOffset? EndsAt,
    int TierIndex,
    int SetIndex,
    int SetCount,
    GuildRaidDifficulty Difficulty,
    GuildRaidBossStatusResponse Boss,
    IReadOnlyList<GuildRaidPrimeStatusResponse> Primes,
    GuildRaidLastDefeatedResponse? LastDefeated);

/// <summary>A main boss's kill, without the player who made it.</summary>
/// <param name="SetIndex">The boss's set within its rarity, as the season's <c>setIndex</c>.</param>
/// <param name="DefeatedAt">When the killing hit was completed.</param>
public sealed record GuildRaidLastDefeatedResponse(
    string UnitSetId,
    GuildRaidDifficulty Difficulty,
    int SetIndex,
    DateTimeOffset DefeatedAt);

public sealed record GuildRaidBossStatusResponse(
    string UnitSetId,
    int ProgressionIndex,
    int RemainingHp,
    int MaximumHp,
    bool IsUpcoming);

public sealed record GuildRaidPrimeStatusResponse(
    int EncounterIndex,
    string UnitSetId,
    int ProgressionIndex,
    int? RemainingHp,
    int? MaximumHp,
    IReadOnlyList<GuildRaidModifierStatusResponse> Modifiers);

public sealed record GuildRaidModifierStatusResponse(
    string ModifierId,
    string Type,
    string Target,
    string? Subtarget,
    double Amount,
    int? ActivationRemainingHp,
    bool? Active);
