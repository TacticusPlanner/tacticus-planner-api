using System.Collections.Concurrent;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// The roles picked through <c>PUT guild/development/role</c> (<see cref="GuildDevelopmentOptions.RoleSwitch"/>),
/// per profile, in memory: an API restart forgets them and the next roster save restores the game roles.
/// </summary>
public sealed class GuildDevelopmentRoles
{
    private readonly ConcurrentDictionary<ProfileId, (GuildRole Picked, GuildRole Game)> roles = new();

    /// <summary>Picks <paramref name="role"/> for the profile, remembering its game role.</summary>
    public void Pick(ProfileId profileId, GuildRole role, GuildRole currentRole) =>
        roles.AddOrUpdate(profileId, (role, currentRole), (_, existing) => (role, existing.Game));

    /// <summary>Drops the pick and returns the game role it replaced, if there was one.</summary>
    public GuildRole? Clear(ProfileId profileId) =>
        roles.TryRemove(profileId, out var entry) ? entry.Game : null;

    /// <summary>The role to store for a member whose game role is <paramref name="gameRole"/>; refreshes the
    /// remembered game role.</summary>
    public GuildRole Apply(ProfileId? profileId, GuildRole gameRole)
    {
        if (profileId is not { } id || !roles.TryGetValue(id, out var entry))
        {
            return gameRole;
        }

        roles[id] = (entry.Picked, gameRole);
        return entry.Picked;
    }
}
