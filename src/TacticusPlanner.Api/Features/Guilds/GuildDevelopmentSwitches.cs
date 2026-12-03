using Microsoft.Extensions.Options;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// The one way code reads <see cref="GuildDevelopmentOptions"/>: every switch reads off in the Production environment,
/// whatever the configuration or the options registration says. A second guard on top of the options not being bound
/// in Production. Development and Staging turn them on in their configuration.
/// </summary>
public sealed class GuildDevelopmentSwitches(IHostEnvironment environment, IOptions<GuildDevelopmentOptions> options)
{
    private bool Allowed => !environment.IsProduction();

    /// <inheritdoc cref="GuildDevelopmentOptions.SkipLeaderCheck"/>
    public bool SkipLeaderCheck => Allowed && options.Value.SkipLeaderCheck;

    /// <inheritdoc cref="GuildDevelopmentOptions.RoleSwitch"/>
    public bool RoleSwitch => Allowed && options.Value.RoleSwitch;
}
