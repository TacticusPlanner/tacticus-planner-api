namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Testing switches for guilds, on for the local stack and staging. Never bound in the Production environment (see
/// <see cref="DependencyInjection.AddGuildsFeature"/>), so there every switch stays off whatever the configuration
/// says.
/// </summary>
public sealed class GuildDevelopmentOptions
{
    public const string SectionName = "Guilds:Development";

    /// <summary>
    /// Lets any member of the fresh roster register or synchronize the guild, not only its Leader or Co-Leader.
    /// The caller must still be in the roster. For a local stack whose profile is not a leader in the game.
    /// </summary>
    public bool SkipLeaderCheck { get; set; }

    /// <summary>
    /// Enables <c>PUT guild/development/role</c>: the caller picks the role Planner stores for them, kept across
    /// roster saves until they pick their game role again or the API restarts; a reset after a restart syncs the
    /// roster instead. For seeing each role's screens.
    /// </summary>
    public bool RoleSwitch { get; set; }
}
