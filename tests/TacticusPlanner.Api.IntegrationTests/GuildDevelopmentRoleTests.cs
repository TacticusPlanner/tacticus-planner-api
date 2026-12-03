using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Persistence;
using TacticusPlanner.TacticusApi.Models.Guild;
using DomainGuildRole = TacticusPlanner.Domain.Guilds.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary><c>PUT guild/development/role</c>: the role switch for the local stack and staging, never in Production.</summary>
public sealed class GuildDevelopmentRoleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheSwitchIsNotFoundWhenItIsOff()
    {
        await using var factory = new PlannerApiFactory();
        factory.ExtraSettings["Guilds:Development:SkipLeaderCheck"] = "true";
        var (client, _) = await RegisteredOfficerAsync(factory);

        var response = await client.PutAsJsonAsync(
            Path, new SetGuildDevelopmentRoleRequest(DomainGuildRole.Leader), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task TheKeyHolderPickingLeaderGetsTheLeadersViewAndTheGameRoleComesBack()
    {
        await using var factory = SwitchOn();
        var (client, _) = await RegisteredOfficerAsync(factory);

        var leader = await PickAsync(client, DomainGuildRole.Leader);
        Assert.Equal(
            (DomainGuildRole.Leader, GuildClaimStatus.Verified, true, true),
            (leader.CallerRole, leader.CallerClaimState, leader.CanManageMembers, leader.CanSynchronize));
        Assert.Equal(2, leader.Members.Count(member => member.Role == DomainGuildRole.Leader));

        var member = await PickAsync(client, DomainGuildRole.Member);
        Assert.Equal((DomainGuildRole.Member, false), (member.CallerRole, member.CanManageMembers));

        var game = await PickAsync(client, null);
        Assert.Equal(DomainGuildRole.Officer, game.CallerRole);

        var stored = (await client.GetFromJsonAsync<MyGuildResponse>("/api/v1/guild", Ct))!.Guild!;
        Assert.Equal(DomainGuildRole.Officer, stored.CallerRole);
    }

    [Fact]
    public async Task AResetTheApiNoLongerRemembersSyncsTheRosterForTheGameRole()
    {
        await using var factory = SwitchOn();
        var (client, _) = await RegisteredOfficerAsync(factory);
        await PickAsync(client, DomainGuildRole.Leader);

        // An API restart forgets the pick and the game role it replaced.
        using (var scope = factory.Services.CreateScope())
        {
            var profileId = await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().GuildMembers
                .Where(member => member.ProfileId != null)
                .Select(member => member.ProfileId!.Value)
                .SingleAsync(Ct);
            factory.Services.GetRequiredService<GuildDevelopmentRoles>().Clear(profileId);
        }

        var game = await PickAsync(client, null);

        Assert.Equal(DomainGuildRole.Officer, game.CallerRole);
        var stored = (await client.GetFromJsonAsync<MyGuildResponse>("/api/v1/guild", Ct))!.Guild!;
        Assert.Equal(DomainGuildRole.Officer, stored.CallerRole);
    }

    [Fact]
    public async Task InStagingTheConfiguredSwitchesAreOn()
    {
        await using var factory = SwitchOn();
        factory.ExtraServices = services => UseEnvironment(services, Environments.Staging);
        var (client, _) = await RegisteredOfficerAsync(factory);

        var leader = await PickAsync(client, DomainGuildRole.Leader);

        Assert.Equal(DomainGuildRole.Leader, leader.CallerRole);
    }

    [Fact]
    public async Task InProductionTheSwitchesStayOffEvenWhenConfiguredOn()
    {
        await using var factory = SwitchOn();
        factory.ExtraServices = services => UseEnvironment(services, Environments.Production);
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "TAG", "Some Guild", 1, (tacticusUserId, GuildRole.OFFICER, 10, null)));

        var register = await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), Ct);
        var pick = await client.PutAsJsonAsync(Path, new SetGuildDevelopmentRoleRequest(DomainGuildRole.Leader), Ct);

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.NotFound), (register.StatusCode, pick.StatusCode));
    }

    [Fact]
    public async Task ACallerWithoutAGuildIsNotLinked()
    {
        await using var factory = SwitchOn();
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);

        var response = await client.PutAsJsonAsync(
            Path, new SetGuildDevelopmentRoleRequest(DomainGuildRole.Leader), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("\"guildNotLinked\"", await response.Content.ReadAsStringAsync(Ct));
    }

    private const string Path = "/api/v1/guild/development/role";

    private static void UseEnvironment(IServiceCollection services, string name)
    {
        services.RemoveAll<IHostEnvironment>();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment
        {
            EnvironmentName = name,
            ApplicationName = typeof(Program).Assembly.GetName().Name!,
            ContentRootPath = AppContext.BaseDirectory,
        });
    }

    private static PlannerApiFactory SwitchOn()
    {
        var factory = new PlannerApiFactory();
        factory.ExtraSettings["Guilds:Development:SkipLeaderCheck"] = "true";
        factory.ExtraSettings["Guilds:Development:RoleSwitch"] = "true";
        return factory;
    }

    /// <summary>An Officer who registered the guild with its key; the guild's real Leader has no Planner account.</summary>
    private static async Task<(HttpClient Client, Guid TacticusUserId)> RegisteredOfficerAsync(PlannerApiFactory factory)
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "TAG", "Some Guild", 1,
                (Guid.NewGuid(), GuildRole.LEADER, 10, null),
                (tacticusUserId, GuildRole.OFFICER, 10, null)));
        (await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), Ct))
            .EnsureSuccessStatusCode();
        return (client, tacticusUserId);
    }

    private static async Task<RegisteredGuildResponse> PickAsync(HttpClient client, DomainGuildRole? role)
    {
        var response = await client.PutAsJsonAsync(Path, new SetGuildDevelopmentRoleRequest(role), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RegisteredGuildResponse>(Ct))!;
    }
}
