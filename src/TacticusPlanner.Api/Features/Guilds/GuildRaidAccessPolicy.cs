using TacticusPlanner.Domain.Guilds;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>What a caller may read of the guild's stored raid hits (spec: guild-raid-access).</summary>
public enum GuildRaidAccess
{
    /// <summary>No hits and no aggregates.</summary>
    None,

    /// <summary>The caller's own hits and figures only.</summary>
    Own,

    /// <summary>The guild's aggregates without anything of the caller's own: an unconfirmed claim does not prove
    /// whose hits those are.</summary>
    GuildAggregates,

    /// <summary>The caller's own hits and figures, and the guild's aggregates.</summary>
    OwnAndAggregates,

    /// <summary>Every hit and every player's figures.</summary>
    WholeGuild,
}

/// <summary>The single place that turns a caller's role and claim into their raid access.</summary>
public static class GuildRaidAccessPolicy
{
    public static GuildRaidAccess Effective(GuildMember caller, Guild guild) =>
        Effective(caller.Role, GuildClaimEvaluator.StateOf(caller), guild.RaidAccessOfficer, guild.RaidAccessMember);

    public static GuildRaidAccess Effective(
        GuildRole role, GuildClaimState claim, GuildRaidAccessLevel officer, GuildRaidAccessLevel member)
    {
        var configured = GuildClaimEvaluator.IsLeader(role)
            ? GuildRaidAccessLevel.WholeGuild
            : role == GuildRole.Officer ? officer : member;
        return claim switch
        {
            GuildClaimState.Verified => ToAccess(configured),
            GuildClaimState.Pending when GuildClaimEvaluator.IsLeader(role)
                || configured is GuildRaidAccessLevel.OwnAndAggregates or GuildRaidAccessLevel.WholeGuild
                => GuildRaidAccess.GuildAggregates,
            _ => GuildRaidAccess.None,
        };
    }

    /// <summary>Whether the caller may read their own hits and figures.</summary>
    public static bool ReadsOwn(GuildRaidAccess access) =>
        access is GuildRaidAccess.Own or GuildRaidAccess.OwnAndAggregates or GuildRaidAccess.WholeGuild;

    /// <summary>Whether the caller may read the guild's aggregates.</summary>
    public static bool ReadsAggregates(GuildRaidAccess access) =>
        access is GuildRaidAccess.GuildAggregates or GuildRaidAccess.OwnAndAggregates or GuildRaidAccess.WholeGuild;

    private static GuildRaidAccess ToAccess(GuildRaidAccessLevel level) => level switch
    {
        GuildRaidAccessLevel.Own => GuildRaidAccess.Own,
        GuildRaidAccessLevel.OwnAndAggregates => GuildRaidAccess.OwnAndAggregates,
        GuildRaidAccessLevel.WholeGuild => GuildRaidAccess.WholeGuild,
        _ => GuildRaidAccess.None,
    };
}
