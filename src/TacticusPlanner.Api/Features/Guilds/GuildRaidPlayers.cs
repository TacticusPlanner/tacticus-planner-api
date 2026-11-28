using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>How a hits or summary response names a player (spec: guild-raid-performance): the random id of the
/// guild's player record, never a hash, a Tacticus id or a profile id.</summary>
/// <param name="Label">The assigned name, else the linked player name of a current member, else the masked Tacticus
/// id, else <see langword="null"/>.</param>
public sealed record GuildRaidPlayerRef(Guid PlayerId, string? Label, bool IsCaller, bool IsFormer);

/// <summary>Resolves the attacker of a stored hit to the <see cref="GuildRaidPlayerRef"/> a response shows.</summary>
public static class GuildRaidPlayers
{
    /// <returns>Every player of <paramref name="players"/>, keyed by <see cref="GuildClaimEvaluator.Key"/> of their
    /// hash.</returns>
    public static IReadOnlyDictionary<string, GuildRaidPlayerRef> Resolve(
        IEnumerable<GuildPlayer> players, IEnumerable<GuildMember> currentMembers, TacticusUserIdHash? callerHash)
    {
        var membersByKey = currentMembers
            .Where(member => member.TacticusUserIdHash is not null)
            .ToDictionary(member => GuildClaimEvaluator.Key(member.TacticusUserIdHash!.Value), StringComparer.Ordinal);
        var callerKey = callerHash is { } hash ? GuildClaimEvaluator.Key(hash) : null;

        return players.ToDictionary(
            player => GuildClaimEvaluator.Key(player.TacticusUserIdHash),
            player =>
            {
                var key = GuildClaimEvaluator.Key(player.TacticusUserIdHash);
                var member = membersByKey.GetValueOrDefault(key);
                var label = player.AssignedName
                    ?? member?.LinkedPlayerName
                    ?? (player.TacticusUserIdSuffix is { } suffix ? SecretMasker.Mask(MaskedIdPrefix + suffix) : null);
                return new GuildRaidPlayerRef(player.Id.Value, label, key == callerKey, member is null);
            },
            StringComparer.Ordinal);
    }

    // The mask shows the last four characters only, so any prefix of the right length gives the guildmates' view.
    private const string MaskedIdPrefix = "00000000";
}
