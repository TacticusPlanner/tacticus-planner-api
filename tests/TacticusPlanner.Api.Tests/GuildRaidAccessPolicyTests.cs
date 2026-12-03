using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;

namespace TacticusPlanner.Api.Tests;

public sealed class GuildRaidAccessPolicyTests
{
    private static readonly GuildRaidAccessLevel[] Levels = Enum.GetValues<GuildRaidAccessLevel>();

    public static TheoryData<GuildRole, GuildRaidAccessLevel> RolesAndLevels()
    {
        var data = new TheoryData<GuildRole, GuildRaidAccessLevel>();
        foreach (var role in Enum.GetValues<GuildRole>())
        {
            foreach (var level in Levels)
            {
                data.Add(role, level);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(RolesAndLevels))]
    public void VerifiedCallersGetTheirRolesLevelAndLeadersTheWholeGuild(GuildRole role, GuildRaidAccessLevel level)
    {
        var access = Effective(role, GuildClaimState.Verified, level);

        var expected = role is GuildRole.Leader or GuildRole.CoLeader
            ? GuildRaidAccess.WholeGuild
            : level switch
            {
                GuildRaidAccessLevel.None => GuildRaidAccess.None,
                GuildRaidAccessLevel.Own => GuildRaidAccess.Own,
                GuildRaidAccessLevel.OwnAndAggregates => GuildRaidAccess.OwnAndAggregates,
                _ => GuildRaidAccess.WholeGuild,
            };
        Assert.Equal(expected, access);
    }

    [Theory]
    [MemberData(nameof(RolesAndLevels))]
    public void PendingCallersGetAtMostTheGuildsAggregates(GuildRole role, GuildRaidAccessLevel level)
    {
        var access = Effective(role, GuildClaimState.Pending, level);

        var aggregates = role is GuildRole.Leader or GuildRole.CoLeader
            || level is GuildRaidAccessLevel.OwnAndAggregates or GuildRaidAccessLevel.WholeGuild;
        Assert.Equal(aggregates ? GuildRaidAccess.GuildAggregates : GuildRaidAccess.None, access);
    }

    [Theory]
    [MemberData(nameof(RolesAndLevels))]
    public void RejectedCallersGetNothing(GuildRole role, GuildRaidAccessLevel level) =>
        Assert.Equal(GuildRaidAccess.None, Effective(role, GuildClaimState.Rejected, level));

    [Fact]
    public void OfficersAndMembersReadTheirOwnRolesLevel()
    {
        Assert.Equal(GuildRaidAccess.Own, GuildRaidAccessPolicy.Effective(
            GuildRole.Officer, GuildClaimState.Verified, Settings(GuildRaidAccessLevel.Own, GuildRaidAccessLevel.WholeGuild)));
        Assert.Equal(GuildRaidAccess.WholeGuild, GuildRaidAccessPolicy.Effective(
            GuildRole.Member, GuildClaimState.Verified, Settings(GuildRaidAccessLevel.Own, GuildRaidAccessLevel.WholeGuild)));
    }

    [Fact]
    public void OnlyUnconfirmedAndAggregateLevelsWithholdOwnFigures()
    {
        Assert.False(GuildRaidAccessPolicy.ReadsOwn(GuildRaidAccess.GuildAggregates));
        Assert.False(GuildRaidAccessPolicy.ReadsAggregates(GuildRaidAccess.Own));
        Assert.True(GuildRaidAccessPolicy.ReadsOwn(GuildRaidAccess.OwnAndAggregates));
        Assert.True(GuildRaidAccessPolicy.ReadsAggregates(GuildRaidAccess.OwnAndAggregates));
    }

    // Officer and Member get the same level, so the role decides only through leadership.
    private static GuildRaidAccess Effective(GuildRole role, GuildClaimState claim, GuildRaidAccessLevel level) =>
        GuildRaidAccessPolicy.Effective(role, claim, Settings(level, level));

    private static GuildRaidSettings Settings(GuildRaidAccessLevel officer, GuildRaidAccessLevel member) => new()
    {
        Access = new Dictionary<GuildRole, GuildRaidAccessLevel> { [GuildRole.Officer] = officer, [GuildRole.Member] = member },
    };
}
