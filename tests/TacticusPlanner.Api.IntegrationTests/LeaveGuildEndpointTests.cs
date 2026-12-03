using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Persistence;
using TacticusPlanner.TacticusApi.Models.Guild;

namespace TacticusPlanner.Api.IntegrationTests;

public sealed class LeaveGuildEndpointTests : IAsyncLifetime
{
    private const string LeaveRoute = "/api/v1/guild/membership";

    private readonly PlannerApiFactory factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => factory.DisposeAsync();

    [Fact]
    public async Task UnauthenticatedRequestIsRejected()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.NoAuthHeader, "1");

        var response = await client.DeleteAsync(LeaveRoute, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UnprovisionedAccountIsNotFound()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"guild-leave-{Guid.NewGuid()}");

        var response = await client.DeleteAsync(LeaveRoute, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CallerWithNoGuildGetsNoContent()
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);

        var response = await client.DeleteAsync(LeaveRoute, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task PlainMemberWhoseGuildKeyIsRejectedCanLeaveWithoutAnUpstreamCall()
    {
        var scenario = await RegisterAsync();
        factory.TacticusApi.ConfigureGuildRejection(scenario.Token, HttpStatusCode.Unauthorized);
        var calls = factory.TacticusApi.GuildCallCount(scenario.Token);

        var response = await scenario.Member.DeleteAsync(LeaveRoute, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(calls, factory.TacticusApi.GuildCallCount(scenario.Token));
        Assert.Equal(MyGuildState.Unregistered, (await GetGuildAsync(scenario.Member)).State);

        // Only the caller's link is gone: the guild, the leader's link and the member's roster row stay.
        Assert.Equal(MyGuildState.Registered, (await GetGuildAsync(scenario.Leader)).State);
        var memberRow = await MemberRowAsync(scenario.MemberTacticusUserId);
        Assert.Null(memberRow.ProfileId);
        Assert.Null(memberRow.LinkedPlayerName);
        Assert.Null(memberRow.LastActiveInPlannerOn);
        Assert.Null(memberRow.VerifiedProfileId);
    }

    [Fact]
    public async Task LeaderWhoseGuildKeyIsRejectedCanLeaveAndTheGuildIsKept()
    {
        var scenario = await RegisterAsync();
        factory.TacticusApi.ConfigureGuildRejection(scenario.Token, HttpStatusCode.Unauthorized);

        var response = await scenario.Leader.DeleteAsync(LeaveRoute, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(MyGuildState.Unregistered, (await GetGuildAsync(scenario.Leader)).State);
        Assert.Equal(MyGuildState.Registered, (await GetGuildAsync(scenario.Member)).State);
    }

    [Fact]
    public async Task CallerWhoLeftCanRegisterAnotherGuild()
    {
        var scenario = await RegisterAsync();
        (await scenario.Leader.DeleteAsync(LeaveRoute, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var newToken = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            newToken,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "NEW", "New Guild", 1, (scenario.LeaderTacticusUserId, GuildRole.LEADER, 10, null))
        );
        var response = await scenario.Leader.PostAsJsonAsync(
            "/api/v1/guild/register", new RegisterGuildRequest(newToken), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var guild = await GetGuildAsync(scenario.Leader);
        Assert.Equal(MyGuildState.Registered, guild.State);
        Assert.Equal("NEW", guild.Guild!.Tag);
    }

    [Fact]
    public async Task MemberStillInTheGuildIsLinkedAgainByTheNextSync()
    {
        var scenario = await RegisterAsync();
        (await scenario.Member.DeleteAsync(LeaveRoute, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        await GuildTestHelpers.ExpireSyncCooldownAsync(factory);

        (await scenario.Leader.PostAsync("/api/v1/guild/sync", null, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        Assert.Equal(MyGuildState.Registered, (await GetGuildAsync(scenario.Member)).State);
    }

    private async Task<Scenario> RegisterAsync()
    {
        var (leader, leaderTacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var (member, memberTacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(),
                "TAG",
                "Guild",
                1,
                (leaderTacticusUserId, GuildRole.LEADER, 10, null),
                (memberTacticusUserId, GuildRole.MEMBER, 5, null)
            )
        );
        (await leader.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();
        return new Scenario(leader, leaderTacticusUserId, member, memberTacticusUserId, token);
    }

    private static async Task<MyGuildResponse> GetGuildAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/guild", TestContext.Current.CancellationToken))
            .Content.ReadFromJsonAsync<MyGuildResponse>(TestContext.Current.CancellationToken))!;

    private async Task<Domain.Guilds.GuildMember> MemberRowAsync(Guid tacticusUserId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var rows = await db.GuildMembers.IgnoreQueryFilters().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        return rows.Single(row => row.TacticusUserId.Value == tacticusUserId.ToString());
    }

    private sealed record Scenario(
        HttpClient Leader, Guid LeaderTacticusUserId, HttpClient Member, Guid MemberTacticusUserId, string Token);
}
