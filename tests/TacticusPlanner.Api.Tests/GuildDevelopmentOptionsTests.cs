using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TacticusPlanner.Api.Features.Guilds;

namespace TacticusPlanner.Api.Tests;

/// <summary><see cref="GuildDevelopmentOptions"/> is bound only in Development, so the leader-check switch can never
/// reach another environment through configuration.</summary>
public sealed class GuildDevelopmentOptionsTests
{
    [Theory]
    [InlineData("Development", true)]
    [InlineData("Staging", false)]
    [InlineData("Production", false)]
    public void SwitchesAreHonouredOnlyInDevelopment(string environmentName, bool expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Guilds:Development:SkipLeaderCheck"] = "true",
                ["Guilds:Development:RoleSwitch"] = "true",
            })
            .Build();

        using var services = new ServiceCollection()
            .AddGuildsFeature(new FakeHostEnvironment(environmentName), configuration)
            .BuildServiceProvider();

        var options = services.GetRequiredService<IOptions<GuildDevelopmentOptions>>().Value;
        Assert.Equal((expected, expected), (options.SkipLeaderCheck, options.RoleSwitch));
    }

    [Fact]
    public void SwitchesAreOffByDefaultInDevelopment()
    {
        using var services = new ServiceCollection()
            .AddGuildsFeature(new FakeHostEnvironment("Development"), new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        var options = services.GetRequiredService<IOptions<GuildDevelopmentOptions>>().Value;
        Assert.Equal((false, false), (options.SkipLeaderCheck, options.RoleSwitch));
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Staging", false)]
    [InlineData("Production", false)]
    [InlineData("development-like", false)]
    public void SwitchesReadOffOutsideDevelopmentEvenWhenTheOptionsAreForcedOn(string environmentName, bool expected)
    {
        var forced = Options.Create(new GuildDevelopmentOptions { SkipLeaderCheck = true, RoleSwitch = true });

        var switches = new GuildDevelopmentSwitches(new FakeHostEnvironment(environmentName), forced);

        Assert.Equal((expected, expected), (switches.SkipLeaderCheck, switches.RoleSwitch));
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = "TacticusPlanner.Api.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
