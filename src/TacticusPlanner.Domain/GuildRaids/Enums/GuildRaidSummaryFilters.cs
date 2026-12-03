namespace TacticusPlanner.Domain.GuildRaids.Enums;

// The summary filters. A guild's default filter stores them in GuildRaidSettings by member name: renaming a member
// needs a data migration.

/// <summary>Which encounters the summary counts: main bosses, primes, or both.</summary>
public enum GuildRaidEncounterFilter
{
    Boss,
    Primes,
    All,
}

/// <summary>Which damage the summary counts: battle hits, bombs, or both.</summary>
public enum GuildRaidDamageFilter
{
    Battle,
    Bomb,
    All,
}

/// <summary>Whether the summary counts the hits that killed a main boss.</summary>
public enum GuildRaidKillsFilter
{
    Include,
    Exclude,
}
