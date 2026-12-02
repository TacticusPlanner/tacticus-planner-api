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

    /// <summary>The game role the profile's pick replaced, if there is a pick; nothing changes.</summary>
    public GuildRole? GameRoleOf(ProfileId profileId) =>
        roles.TryGetValue(profileId, out var entry) ? entry.Game : null;

    /// <summary>Drops the pick; call it once the game role is stored again.</summary>
    public void Clear(ProfileId profileId) => roles.TryRemove(profileId, out _);

    /// <summary>The role to store for a member whose game role is <paramref name="gameRole"/>; refreshes the
    /// remembered game role.</summary>
    public GuildRole Apply(ProfileId? profileId, GuildRole gameRole)
    {
        while (profileId is { } id && roles.TryGetValue(id, out var entry))
        {
            // Only replaces the entry it read, so a pick cleared meanwhile stays cleared.
            if (roles.TryUpdate(id, (entry.Picked, gameRole), entry))
            {
                return entry.Picked;
            }
        }

        return gameRole;
    }
}
