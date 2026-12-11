using System.Net;
using TacticusPlanner.Api.Features.CurrentUser;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.TacticusApi.Models.Guild;
using DomainGuildRole = TacticusPlanner.Domain.Guilds.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

public sealed class RegisterGuildEndpointTests : IAsyncLifetime
{
    private readonly PlannerApiFactory factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => factory.DisposeAsync();

    [Fact]
    public async Task UnauthenticatedRequestIsRejected()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.NoAuthHeader, "1");

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest("token"),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UnprovisionedAccountIsNotFound()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"guild-register-{Guid.NewGuid()}");

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest("token"),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.Unauthorized, HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.BadRequest, HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound, HttpStatusCode.OK)]
    public async Task GuildRaidAccessDecidesWhetherTheKeyRegisters(HttpStatusCode raidStatus, HttpStatusCode expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-only-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(Guid.NewGuid(), "TAG", "Guild", 1, (tacticusUserId, GuildRole.LEADER, 10, null))
        );
        factory.TacticusApi.ConfigureGuildRaidRejection(token, raidStatus);

        var response = await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), ct);

        Assert.Equal(expected, response.StatusCode);
        var mine = await client.GetFromJsonAsync<MyGuildResponse>("/api/v1/guild", ct);
        Assert.Equal(expected == HttpStatusCode.OK, mine!.Guild is not null);
    }

    [Fact]
    public async Task UnreachableGuildRaidApiDoesNotRegisterTheKey()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-raid-down-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(Guid.NewGuid(), "TAG", "Guild", 1, (tacticusUserId, GuildRole.LEADER, 10, null))
        );
        factory.TacticusApi.ConfigureGuildRaidUnavailable(token);

        var response = await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task BlankTokenIsRejected()
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest("   "),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task NoTacticusUserIdConfiguredIsRejected()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"guild-register-{Guid.NewGuid()}");
        await client.GetAsync("/api/v1/account", TestContext.Current.CancellationToken);

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest("some-token"),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CallerAbsentFromFreshRosterIsForbidden()
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(),
                "TAG",
                "Some Guild",
                1,
                (Guid.NewGuid(), GuildRole.LEADER, 10, null)
            )
        );

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CallerBelowCoLeaderIsForbidden()
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(),
                "TAG",
                "Some Guild",
                1,
                (tacticusUserId, GuildRole.OFFICER, 10, null)
            )
        );

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SkipLeaderCheckLetsAnOfficerRegisterInDevelopment()
    {
        await using var developmentFactory = new PlannerApiFactory();
        developmentFactory.ExtraSettings["Guilds:Development:SkipLeaderCheck"] = "true";
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(developmentFactory);
        var token = $"guild-token-{Guid.NewGuid()}";
        developmentFactory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "TAG", "Some Guild", 1, (tacticusUserId, GuildRole.OFFICER, 10, null))
        );

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task SkipLeaderCheckLeavesTheOfficerAnUnconfirmedOfficer()
    {
        await using var developmentFactory = new PlannerApiFactory();
        developmentFactory.ExtraSettings["Guilds:Development:SkipLeaderCheck"] = "true";
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(developmentFactory);
        var token = $"guild-token-{Guid.NewGuid()}";
        developmentFactory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "TAG", "Some Guild", 1, (tacticusUserId, GuildRole.OFFICER, 10, null))
        );

        var guild = (await (await client.PostAsJsonAsync(
                "/api/v1/guild/register",
                new RegisterGuildRequest(token),
                TestContext.Current.CancellationToken
            )).Content.ReadFromJsonAsync<RegisteredGuildResponse>(TestContext.Current.CancellationToken))!;

        Assert.Equal(
            (DomainGuildRole.Officer, GuildClaimStatus.Pending, false),
            (guild.CallerRole, guild.CallerClaimState, guild.CanManageMembers));
    }

    [Fact]
    public async Task SkipLeaderCheckStillRefusesACallerAbsentFromTheRoster()
    {
        await using var developmentFactory = new PlannerApiFactory();
        developmentFactory.ExtraSettings["Guilds:Development:SkipLeaderCheck"] = "true";
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(developmentFactory);
        var token = $"guild-token-{Guid.NewGuid()}";
        developmentFactory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "TAG", "Some Guild", 1, (Guid.NewGuid(), GuildRole.LEADER, 10, null))
        );

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task MalformedUpstreamDataIsRejected()
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";

        // Duplicate member ids in the upstream response are invalid, regardless of the caller's own role.
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(),
                "TAG",
                "Some Guild",
                1,
                (tacticusUserId, GuildRole.LEADER, 10, null),
                (tacticusUserId, GuildRole.LEADER, 10, null)
            )
        );

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task AKeyTacticusRefusesIsUnprocessableWithItsIssueCode(HttpStatusCode upstream)
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildRejection(token, upstream);

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.ReadProblemAsync();
        Assert.Equal(TacticusApiKeyRejection.IssueCode, problem["issueCode"]!.GetValue<string>());
        Assert.Contains("Guild scope", problem["detail"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task OtherUpstreamRejectionsAreBadRequests(HttpStatusCode upstream)
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildRejection(token, upstream);

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpstreamUnavailableReturnsServiceUnavailable()
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildUnavailable(token);

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task SuccessfulRegistrationPersistsAndReturnsTheGuild()
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        var guildId = Guid.NewGuid();

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                guildId,
                "TAG",
                "My Guild",
                7,
                (tacticusUserId, GuildRole.LEADER, 10, null)
            )
        );

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<RegisteredGuildResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.Equal("TAG", body.Tag);
        Assert.Equal("My Guild", body.Name);
        Assert.Equal(7, body.Level);
        Assert.Equal(guildId, body.TacticusGuildId);
        Assert.Equal(DomainGuildRole.Leader, body.CallerRole);
        Assert.True(body.CanSynchronize);
        Assert.Single(body.Members);
    }

    [Fact]
    public async Task ReRegisteringTheSameUpstreamGuildUpdatesRatherThanDuplicating()
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"guild-token-{Guid.NewGuid()}";
        var guildId = Guid.NewGuid();

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(guildId, "TAG", "Original Name", 1, (tacticusUserId, GuildRole.LEADER, 10, null))
        );
        var first = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );
        var firstBody = await first.Content.ReadFromJsonAsync<RegisteredGuildResponse>(TestContext.Current.CancellationToken);

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(guildId, "TAG", "Renamed", 2, (tacticusUserId, GuildRole.LEADER, 10, null))
        );
        var second = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );
        var secondBody = await second.Content.ReadFromJsonAsync<RegisteredGuildResponse>(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotNull(firstBody);
        Assert.NotNull(secondBody);
        Assert.Equal(firstBody.GuildId, secondBody.GuildId);
        Assert.Equal("Renamed", secondBody.Name);
        Assert.Equal(2, secondBody.Level);
    }

    [Fact]
    public async Task FirstRegistrationReportsGuildRegistered()
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var analyticsId = await GetAnalyticsIdAsync(client);
        var token = $"guild-token-{Guid.NewGuid()}";

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(),
                "TAG",
                "Some Guild",
                1,
                (tacticusUserId, GuildRole.LEADER, 10, null)
            )
        );

        var response = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(factory.Analytics.GetEvents(analyticsId), eventName => eventName == "guild_registered");
    }

    [Fact]
    public async Task ReRegisteringAnExistingGuildDoesNotReReportGuildRegistered()
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var analyticsId = await GetAnalyticsIdAsync(client);
        var token = $"guild-token-{Guid.NewGuid()}";
        var guildId = Guid.NewGuid();

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(guildId, "TAG", "Some Guild", 1, (tacticusUserId, GuildRole.LEADER, 10, null))
        );
        await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), TestContext.Current.CancellationToken);

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(guildId, "TAG", "Renamed", 2, (tacticusUserId, GuildRole.LEADER, 10, null))
        );
        var second = await client.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Single(factory.Analytics.GetEvents(analyticsId), eventName => eventName == "guild_registered");
    }

    [Fact]
    public async Task RejectedRegistrationDoesNotReportGuildRegistered()
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var analyticsId = await GetAnalyticsIdAsync(client);
        var token = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildRejection(token, HttpStatusCode.Unauthorized);

        await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), TestContext.Current.CancellationToken);

        Assert.DoesNotContain("guild_registered", factory.Analytics.GetEvents(analyticsId));
    }

    [Fact]
    public async Task NoEmittedEventCarriesPersonalOrGuildData()
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var analyticsId = await GetAnalyticsIdAsync(client);
        var token = $"guild-token-{Guid.NewGuid()}";

        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(),
                "TAG",
                "A Very Identifiable Guild Name",
                1,
                (tacticusUserId, GuildRole.LEADER, 10, null)
            )
        );
        await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), TestContext.Current.CancellationToken);

        // IProductAnalytics.GuildRegistered(string analyticsId) has no properties parameter at all - there
        // is no channel for the guild name, tacticus user id, or account id to travel through. This asserts
        // the recorded event carries only the event name and analytics id, and that the analytics id itself
        // (the one value that does travel) doesn't encode either.
        var events = factory.Analytics.GetEvents(analyticsId);
        Assert.Single(events, eventName => eventName == "guild_registered");
        Assert.DoesNotContain("A Very Identifiable Guild Name", analyticsId, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(tacticusUserId.ToString(), analyticsId, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> GetAnalyticsIdAsync(HttpClient client)
    {
        var body = await (await client.GetAsync("/api/v1/account", TestContext.Current.CancellationToken))
            .Content.ReadFromJsonAsync<CurrentUserResponse>(TestContext.Current.CancellationToken);
        return body!.AnalyticsId;
    }

    [Fact]
    public async Task AlreadyConfiguredProfileIsLinkedImmediatelyOnRegistration()
    {
        var (leaderClient, leaderTacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory, "guild-register-leader");
        var (_, memberTacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory, "guild-register-member");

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

        var response = await leaderClient.PostAsJsonAsync(
            "/api/v1/guild/register",
            new RegisterGuildRequest(token),
            TestContext.Current.CancellationToken
        );
        var body = await response.Content.ReadFromJsonAsync<RegisteredGuildResponse>(TestContext.Current.CancellationToken);

        Assert.NotNull(body);
        var memberEntry = body.Members.Single(member => member.Role == DomainGuildRole.Member);
        Assert.True(memberEntry.IsLinked);
    }

    [Fact]
    public async Task MemberWhoMovedGuildsIsRelinkedToTheNewGuildOnRegistration()
    {
        var ct = TestContext.Current.CancellationToken;
        var (oldLeaderClient, oldLeaderId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var (newLeaderClient, newLeaderId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var (_, movedMemberId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);

        var oldToken = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            oldToken,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "OLD", "Old Guild", 1,
                (oldLeaderId, GuildRole.LEADER, 10, null),
                (movedMemberId, GuildRole.MEMBER, 5, null)));
        (await oldLeaderClient.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(oldToken), ct))
            .EnsureSuccessStatusCode();

        // The member has since joined another guild; the old guild has not synced, so its roster still links them.
        var newToken = $"guild-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            newToken,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), "NEW", "New Guild", 1,
                (newLeaderId, GuildRole.LEADER, 10, null),
                (movedMemberId, GuildRole.MEMBER, 5, null)));
        var response = await newLeaderClient.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(newToken), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var newGuild = await response.Content.ReadFromJsonAsync<RegisteredGuildResponse>(ct);
        Assert.True(newGuild!.Members.Single(member => member.Role == DomainGuildRole.Member).IsLinked);

        var oldGuild = await (await oldLeaderClient.GetAsync("/api/v1/guild", ct)).Content.ReadFromJsonAsync<MyGuildResponse>(ct);
        Assert.False(oldGuild!.Guild!.Members.Single(member => member.Role == DomainGuildRole.Member).IsLinked);
    }
}
