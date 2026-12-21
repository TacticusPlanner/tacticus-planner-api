namespace TacticusPlanner.Domain.GuildRaids.Enums;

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
