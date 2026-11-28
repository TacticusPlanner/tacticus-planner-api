using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Tests;

public sealed class GuildRaidPlayersTests
{
    private static readonly GuildId Guild = GuildId.From(Guid.NewGuid());

    [Fact]
    public void LabelsByAssignedNameThenLinkedNameThenMaskedId()
    {
        var (named, linked, plain) = (Player(1, "3bc4", "Kraken"), Player(2, "9d06"), Player(3, "a342"));
        var members = new[] { Member(1, "Bob"), Member(2, "Robert"), Member(3, null) };

        var refs = GuildRaidPlayers.Resolve([named, linked, plain], members, callerHash: null);

        Assert.Equal("Kraken", refs[Key(1)].Label);
        Assert.Equal("Robert", refs[Key(2)].Label);
        Assert.Equal("••••••••a342", refs[Key(3)].Label);
        Assert.All(refs.Values, player => Assert.False(player.IsFormer));
    }

    [Fact]
    public void FormerMembersKeepTheirNameButNotALinkedOne()
    {
        var refs = GuildRaidPlayers.Resolve(
            [Player(1, "3bc4", "Kraken"), Player(2, "9d06")], currentMembers: [], callerHash: null);

        Assert.Equal(("Kraken", true), (refs[Key(1)].Label, refs[Key(1)].IsFormer));
        Assert.Equal("••••••••9d06", refs[Key(2)].Label);
    }

    [Fact]
    public void PlayersWithoutASuffixOrNameHaveNoLabel()
    {
        var refs = GuildRaidPlayers.Resolve([Player(1, suffix: null)], [], callerHash: null);

        Assert.Null(refs[Key(1)].Label);
    }

    [Fact]
    public void MarksTheCallerAndUsesThePlayersRandomId()
    {
        var player = Player(1, "3bc4");

        var refs = GuildRaidPlayers.Resolve([player, Player(2, "9d06")], [Member(1, null)], Hash(1));

        Assert.Equal((player.Id.Value, true), (refs[Key(1)].PlayerId, refs[Key(1)].IsCaller));
        Assert.False(refs[Key(2)].IsCaller);
    }

    private static TacticusUserIdHash Hash(byte seed) => TacticusUserIdHash.From(Enumerable.Repeat(seed, 32).ToArray());

    private static string Key(byte seed) => GuildClaimEvaluator.Key(Hash(seed));

    private static GuildPlayer Player(byte seed, string? suffix, string? assignedName = null) => new()
    {
        Id = GuildPlayerId.From(Guid.NewGuid()),
        GuildId = Guild,
        TacticusUserIdHash = Hash(seed),
        TacticusUserIdSuffix = suffix,
        AssignedName = assignedName,
    };

    private static GuildMember Member(byte seed, string? linkedName) => new()
    {
        Id = GuildMemberId.From(Guid.NewGuid()),
        GuildId = Guild,
        TacticusUserId = TacticusUserId.From(Guid.NewGuid().ToString()),
        TacticusUserIdHash = Hash(seed),
        LinkedPlayerName = linkedName,
    };
}
