using Microsoft.Extensions.Options;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// The one way code reads <see cref="GuildDevelopmentOptions"/>: every switch reads off unless the host runs in the
/// Development environment, whatever the configuration or the options registration says. A second guard on top of
/// the options being bound only in Development.
/// </summary>
public sealed class GuildDevelopmentSwitches(IHostEnvironment environment, IOptions<GuildDevelopmentOptions> options)
{
    private bool IsDevelopment => environment.IsDevelopment();

    /// <inheritdoc cref="GuildDevelopmentOptions.SkipLeaderCheck"/>
    public bool SkipLeaderCheck => IsDevelopment && options.Value.SkipLeaderCheck;

    /// <inheritdoc cref="GuildDevelopmentOptions.RoleSwitch"/>
    public bool RoleSwitch => IsDevelopment && options.Value.RoleSwitch;
}
