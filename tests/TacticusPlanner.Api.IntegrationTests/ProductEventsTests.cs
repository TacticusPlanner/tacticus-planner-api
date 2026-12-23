using System.Net;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.CurrentUser;
using TacticusPlanner.Api.Features.Goals;
using TacticusPlanner.Api.Features.Projects;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.V1Import;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.Projects;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>The activation, goal and project events of specs/product-analytics-events/spec.md, as the recording
/// analytics double sees them.</summary>
public sealed class ProductEventsTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CreateGoalRequest Rank(int end) => new(
        GoalEntityType.Character,
        "blackTerminator",
        GoalType.Rank,
        new CreateGoalConfigRequest(Rank: new RankTargetRequest(1, false, 0, end, false, 0)),
        null);

    private static async Task<string> AnalyticsIdAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUserResponse>("/api/v1/account", Ct))!.AnalyticsId;

    private async Task<string> ConnectKeyAsync(HttpClient client)
    {
        var token = $"key-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigurePlayerResponse(token, FakeTacticusApi.BuildPlayerResponse());
        (await client.PutAsJsonAsync("/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(token, null), Ct))
            .EnsureSuccessStatusCode();
        return token;
    }

    [Fact]
    public async Task KeyThenNameReportsTheConnectionAndSetupCompletedOnce()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);

        await ConnectKeyAsync(client);
        (await client.PutAsJsonAsync("/api/v1/account/display-name", new { displayName = "Ada" }, Ct)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync("/api/v1/account/display-name", new { displayName = "Ada Again" }, Ct)).EnsureSuccessStatusCode();
        await ConnectKeyAsync(client);

        Assert.Equal(
            [
                new TacticusAccountConnected(ConnectionSource.Settings, ConnectionOutcome.Ok, IsFirst: true),
                new TacticusAccountConnected(ConnectionSource.Settings, ConnectionOutcome.Ok, IsFirst: false),
            ],
            factory.Analytics.GetReported<TacticusAccountConnected>(analyticsId));
        Assert.Equal(
            [new AccountSetupCompleted(SetupStep.Name)], factory.Analytics.GetReported<AccountSetupCompleted>(analyticsId));
    }

    [Fact]
    public async Task NameThenKeyReportsSetupCompletedAtTheKeyStep()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);

        (await client.PutAsJsonAsync("/api/v1/account/display-name", new { displayName = "Ada" }, Ct)).EnsureSuccessStatusCode();
        Assert.Empty(factory.Analytics.GetReported<AccountSetupCompleted>(analyticsId));
        await ConnectKeyAsync(client);

        Assert.Equal(
            [new AccountSetupCompleted(SetupStep.TacticusKey)],
            factory.Analytics.GetReported<AccountSetupCompleted>(analyticsId));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, FakeTacticusApi.UnknownKeyBody, KeyRejectionReason.Refused)]
    [InlineData(HttpStatusCode.Forbidden, FakeTacticusApi.MissingScopeBody, KeyRejectionReason.MissingScope)]
    [InlineData(HttpStatusCode.Forbidden, "<html>Forbidden</html>", KeyRejectionReason.Refused)]
    [InlineData(HttpStatusCode.Forbidden, null, KeyRejectionReason.Refused)]
    [InlineData(HttpStatusCode.NotFound, null, KeyRejectionReason.Refused)]
    public async Task ARejectedKeyIsReportedWithTacticusReason(
        HttpStatusCode upstream, string? body, KeyRejectionReason reason)
    {
        var token = Guid.NewGuid().ToString();
        factory.TacticusApi.ConfigurePlayerRejection(token, upstream, body);

        await AssertKeyRejectedAsync(token, null, HttpStatusCode.BadRequest, reason);
    }

    [Fact]
    public async Task ARejectedKeyThatIsNotAGuidIsReportedAsMalformed()
    {
        var token = $"not-a-key-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigurePlayerRejection(token, HttpStatusCode.Forbidden, FakeTacticusApi.UnknownKeyBody);

        await AssertKeyRejectedAsync(token, null, HttpStatusCode.BadRequest, KeyRejectionReason.Malformed);
    }

    [Fact]
    public async Task AKeyWithNoPlayerIsReportedAsRefused() =>
        await AssertKeyRejectedAsync(Guid.NewGuid().ToString(), null, HttpStatusCode.BadRequest, KeyRejectionReason.Refused);

    [Fact]
    public async Task AKeyThatCouldNotBeCheckedIsReportedAsUpstreamUnavailable()
    {
        var token = Guid.NewGuid().ToString();
        factory.TacticusApi.ConfigurePlayerTimeout(token);

        await AssertKeyRejectedAsync(
            token, null, HttpStatusCode.ServiceUnavailable, KeyRejectionReason.UpstreamUnavailable);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task AKeyTacticusFailsToCheckIsReportedAsUpstreamUnavailable(HttpStatusCode upstream)
    {
        var token = Guid.NewGuid().ToString();
        factory.TacticusApi.ConfigurePlayerRejection(token, upstream);

        await AssertKeyRejectedAsync(
            token, null, HttpStatusCode.ServiceUnavailable, KeyRejectionReason.UpstreamUnavailable);
    }

    [Fact]
    public async Task AKeySubmittedWithAUserIdInUseIsReportedAsInUse()
    {
        var userId = Guid.NewGuid().ToString();
        var other = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var token = await ConnectKeyAsync(other);
        (await other.PutAsJsonAsync(
            "/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(null, userId), Ct))
            .EnsureSuccessStatusCode();

        var analyticsId = await AssertKeyRejectedAsync(token, userId, HttpStatusCode.Conflict, KeyRejectionReason.InUse);
        Assert.Empty(factory.Analytics.GetReported<AccountSetupCompleted>(analyticsId));
    }

    [Fact]
    public async Task AUserIdInUseWithoutANewKeyReportsNoKeySubmission()
    {
        var userId = Guid.NewGuid().ToString();
        var other = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        await ConnectKeyAsync(other);
        (await other.PutAsJsonAsync(
            "/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(null, userId), Ct))
            .EnsureSuccessStatusCode();
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);
        await ConnectKeyAsync(client);

        var response = await client.PutAsJsonAsync(
            "/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(null, userId), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            [new TacticusAccountConnected(ConnectionSource.Settings, ConnectionOutcome.Ok, IsFirst: true)],
            factory.Analytics.GetReported<TacticusAccountConnected>(analyticsId));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, HttpStatusCode.OK, KeyRejectionReason.MissingScope)]
    [InlineData(HttpStatusCode.BadGateway, HttpStatusCode.ServiceUnavailable, KeyRejectionReason.UpstreamUnavailable)]
    [InlineData(null, HttpStatusCode.ServiceUnavailable, KeyRejectionReason.UpstreamUnavailable)]
    public async Task AKeyRejectedInTheV1ImportIsReportedWithItsReason(
        HttpStatusCode? upstream, HttpStatusCode expectedStatus, KeyRejectionReason reason)
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);
        var token = Guid.NewGuid().ToString();
        if (upstream is { } status)
            factory.TacticusApi.ConfigurePlayerRejection(token, status, FakeTacticusApi.MissingScopeBody);
        else
            factory.TacticusApi.ConfigurePlayerTimeout(token);
        var username = factory.V1Client.ConfigureProfile(new TacticusV1Profile(token, null));

        var response = await client.PostAsJsonAsync(
            "/api/v1/account/v1-import",
            new ImportV1ProfileRequest(
                username,
                FakeTacticusV1Client.ValidPassword,
                new ImportV1Selection(true, false, false, false, false, false)),
            Ct);

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(
            [new TacticusAccountConnected(ConnectionSource.V1Import, ConnectionOutcome.Rejected, IsFirst: true, reason)],
            factory.Analytics.GetReported<TacticusAccountConnected>(analyticsId));
    }

    /// <summary>Submits a first key on a new account and returns its analytics id.</summary>
    private async Task<string> AssertKeyRejectedAsync(
        string token, string? userId, HttpStatusCode expectedStatus, KeyRejectionReason reason)
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);

        var response = await client.PutAsJsonAsync(
            "/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(token, userId), Ct);

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(
            [new TacticusAccountConnected(ConnectionSource.Settings, ConnectionOutcome.Rejected, IsFirst: true, reason)],
            factory.Analytics.GetReported<TacticusAccountConnected>(analyticsId));
        return analyticsId;
    }

    [Fact]
    public async Task OnlyTheFirstSuccessfulSyncAndFailedSyncsAreReported()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);
        var token = await ConnectKeyAsync(client);

        (await client.PostAsync("/api/v1/player-data/sync", null, Ct)).EnsureSuccessStatusCode();
        (await client.PostAsync("/api/v1/player-data/sync", null, Ct)).EnsureSuccessStatusCode();
        factory.TacticusApi.ConfigurePlayerRejection(token, HttpStatusCode.Forbidden);
        await client.PostAsync("/api/v1/player-data/sync", null, Ct);

        Assert.Equal(
            [
                new PlayerDataSynced(ConnectionSource.Sync, SyncOutcome.Ok, IsFirst: true),
                new PlayerDataSynced(ConnectionSource.Sync, SyncOutcome.KeyRefused, IsFirst: false),
            ],
            factory.Analytics.GetReported<PlayerDataSynced>(analyticsId));
    }

    [Fact]
    public async Task GoalLifecycleIsReported()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);

        var a = await client.CreateGoalAsync(Rank(3));
        var b = await client.CreateGoalAsync(Rank(4));
        var c = await client.CreateGoalAsync(Rank(5) with { StartPaused = true });
        (await client.PostStatusAsync(a.GoalId, GoalStatus.Completed)).EnsureSuccessStatusCode();
        (await client.PostStatusAsync(b.GoalId, GoalStatus.Archived)).EnsureSuccessStatusCode();
        // Archiving a completed goal is housekeeping, not an abandoned goal.
        (await client.PostStatusAsync(a.GoalId, GoalStatus.Archived)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"/api/v1/goals/{c.GoalId}", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(
            [
                new GoalCreated(GoalType.Rank, GoalEntityType.Character, IsFirst: true, IsInSet: false, IsPaused: false),
                new GoalCreated(GoalType.Rank, GoalEntityType.Character, IsFirst: false, IsInSet: false, IsPaused: false),
                new GoalCreated(GoalType.Rank, GoalEntityType.Character, IsFirst: false, IsInSet: false, IsPaused: true),
            ],
            factory.Analytics.GetReported<GoalCreated>(analyticsId));
        Assert.Equal(
            [new GoalCompleted(GoalType.Rank, GoalEntityType.Character, DaysBucket.UnderOne)],
            factory.Analytics.GetReported<GoalCompleted>(analyticsId));
        Assert.Equal(
            [new GoalArchived(GoalType.Rank, GoalEntityType.Character, DaysBucket.UnderOne)],
            factory.Analytics.GetReported<GoalArchived>(analyticsId));
        Assert.Equal(
            [
                new GoalDeleted(GoalType.Rank, GoalEntityType.Character, GoalStatus.Paused, DaysBucket.UnderOne,
                    GoalAttainment.Unknown, GoalDeleteSource.Unknown),
            ],
            factory.Analytics.GetReported<GoalDeleted>(analyticsId));
    }

    [Theory]
    [InlineData("?attainment=Reached&source=ReachedCard", GoalAttainment.Reached, GoalDeleteSource.ReachedCard)]
    [InlineData("?attainment=NotReached&source=Bulk", GoalAttainment.NotReached, GoalDeleteSource.Bulk)]
    [InlineData("", GoalAttainment.Unknown, GoalDeleteSource.Unknown)]
    // A client newer than the API: analytics values never fail the delete.
    [InlineData("?attainment=Abandoned&source=Shortcut", GoalAttainment.Unknown, GoalDeleteSource.Unknown)]
    public async Task AGoalDeleteReportsItsAttainmentAndSource(
        string query, GoalAttainment attainment, GoalDeleteSource source)
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);
        var goal = await client.CreateGoalAsync(Rank(3));

        var response = await client.DeleteAsync($"/api/v1/goals/{goal.GoalId}{query}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/goals/{goal.GoalId}", Ct)).StatusCode);
        Assert.Equal(
            [
                new GoalDeleted(GoalType.Rank, GoalEntityType.Character, GoalStatus.Active, DaysBucket.UnderOne,
                    attainment, source),
            ],
            factory.Analytics.GetReported<GoalDeleted>(analyticsId));
    }

    [Fact]
    public async Task AGoalSetReportsOneEventPerGoal()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);
        var config = new CreateGoalConfigRequest(Rank: new RankTargetRequest(1, false, 0, 3, false, 0));

        (await client.PostGoalAsync(new CreateCombinedGoalsRequest(
            GoalEntityType.Character, "blackTerminator", null,
            [new CombinedGoalSpec(GoalType.Rank, config, []), new CombinedGoalSpec(GoalType.Rank, config with { Rank = config.Rank! with { End = 4 } }, [0])])))
            .EnsureSuccessStatusCode();

        Assert.Equal(
            [
                new GoalCreated(GoalType.Rank, GoalEntityType.Character, IsFirst: true, IsInSet: true, IsPaused: false),
                new GoalCreated(GoalType.Rank, GoalEntityType.Character, IsFirst: false, IsInSet: true, IsPaused: false),
            ],
            factory.Analytics.GetReported<GoalCreated>(analyticsId));
    }

    [Fact]
    public async Task ProjectLifecycleIsReported()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var analyticsId = await AnalyticsIdAsync(client);

        var first = await CreateProjectAsync(client, "First");
        var second = await CreateProjectAsync(client, "Second");
        var goal = await client.CreateGoalAsync(Rank(3) with { Projects = [new ProjectPriorityRequest(first.ProjectId)] });
        (await client.PostStatusAsync(goal.GoalId, GoalStatus.Completed)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"/api/v1/projects/{first.ProjectId}",
            new UpdateProjectRequest(first.Name, null, null, ProjectStatus.Archived, first.Revision), Ct)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"/api/v1/projects/{second.ProjectId}?deleteGoals=true", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(
            [new ProjectCreated(HasTarget: false, IsFirst: true), new ProjectCreated(HasTarget: false, IsFirst: false)],
            factory.Analytics.GetReported<ProjectCreated>(analyticsId));
        Assert.Equal(
            [new ProjectArchived(HasTarget: false, CountBucket.One, CompletedShare.All, DaysBucket.UnderOne)],
            factory.Analytics.GetReported<ProjectArchived>(analyticsId));
        // No orphaned goals, so nothing was deleted with it.
        Assert.Equal(
            [new ProjectDeleted(HasTarget: false, CountBucket.None, CompletedShare.None, DaysBucket.UnderOne, HasDeletedGoals: false)],
            factory.Analytics.GetReported<ProjectDeleted>(analyticsId));
    }

    private static async Task<ProjectSummaryResponse> CreateProjectAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/v1/projects", new CreateProjectRequest(name, null, null), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectSummaryResponse>(Ct))!;
    }
}
