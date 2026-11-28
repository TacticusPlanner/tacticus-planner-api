namespace TacticusPlanner.Domain.Guilds;

/// <summary>How much of a guild's stored raid hits a role may read (spec: guild-raid-access). Stored per guild
/// for Officers and Members; Leaders and Co-Leaders always read <see cref="WholeGuild"/>.</summary>
public enum GuildRaidAccessLevel
{
    /// <summary>No hits and no aggregates.</summary>
    None,

    /// <summary>The caller's own hits and figures only.</summary>
    Own,

    /// <summary>The caller's own hits and figures, and the guild's aggregates.</summary>
    OwnAndAggregates,

    /// <summary>Every hit and every player's figures.</summary>
    WholeGuild,
}
