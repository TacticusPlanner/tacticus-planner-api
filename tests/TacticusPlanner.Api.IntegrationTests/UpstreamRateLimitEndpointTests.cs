using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.IntegrationTests;

public sealed class UpstreamRateLimitEndpointTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string Sync = "/api/v1/guild/sync";
    private const string PlayerSync = "/api/v1/player-data/sync";
    private const string Integration = "/api/v1/account/tacticus-integration";
    private const string ConfirmWithKey = "/api/v1/guild/claim/confirm-with-key";

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path) =>
        client.PostAsync(path, null, TestContext.Current.CancellationToken);

    private static async Task<List<HttpStatusCode>> RepeatAsync(HttpClient client, string path, int count)
    {
        var statuses = new List<HttpStatusCode>();
        for (var index = 0; index < count; index++)
        {
            statuses.Add((await PostAsync(client, path)).StatusCode);
        }

        return statuses;
    }

    [Fact]
    public async Task SlowPolicyAllowsTenPerHourThenRejectsWithRetryAfterAndIsolatesEndpointsAndProfiles()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, await RepeatAsync(client, Sync, 10));
        var rejected = await PostAsync(client, Sync);

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        var retryAfter = Assert.IsType<TimeSpan>(rejected.Headers.RetryAfter?.Delta);
        Assert.InRange(retryAfter.TotalSeconds, 1, 3600);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostAsync(client, PlayerSync)).StatusCode);

        var other = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostAsync(other, Sync)).StatusCode);
    }

    [Fact]
    public async Task FastPolicyAllowsTenPerMinuteThenRejects()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var body = new UpdateTacticusIntegrationRequest(FakeTacticusApi.ValidKey, null);

        for (var index = 0; index < 10; index++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Integration, body, ct)).StatusCode);
        }

        var rejected = await client.PutAsJsonAsync(Integration, body, ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal("rateLimited", await rejected.ReadIssueCodeAsync());
        Assert.InRange(rejected.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
    }

    [Fact]
    public async Task OtherEndpointsAreNeverLimited()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        for (var index = 0; index < 100; index++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/goals", TestContext.Current.CancellationToken)).StatusCode);
        }
    }

    [Fact]
    public async Task RejectedSyncDoesNotTouchTheLastAttemptedTimestamp()
    {
        var ct = TestContext.Current.CancellationToken;
        var subject = $"rate-limit-{Guid.NewGuid()}";
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory, subject);
        (await client.PutAsJsonAsync(
            "/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(FakeTacticusApi.ValidKey, null), ct))
            .EnsureSuccessStatusCode();
        for (var index = 0; index < new UpstreamRateLimitOptions().PlayerDataSyncPerHour; index++)
        {
            (await PostAsync(client, PlayerSync)).EnsureSuccessStatusCode();
        }

        var before = await LastAttemptedAtAsync(subject);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(client, PlayerSync)).StatusCode);

        Assert.NotNull(before);
        Assert.Equal(before, await LastAttemptedAtAsync(subject));
    }

    [Fact]
    public async Task ConfiguredLimitAppliesBeforeTheProfileIsProvisioned()
    {
        using var limited = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:UpstreamSlowPerHour", "1"));
        var client = limited.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"unprovisioned-{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, Sync)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(client, Sync)).StatusCode);
    }

    [Fact]
    public async Task KeyConfirmationUsesTheSlowPolicyInItsOwnBucket()
    {
        var ct = TestContext.Current.CancellationToken;
        using var limited = factory.WithWebHostBuilder(builder => builder.UseSetting("RateLimiting:UpstreamSlowPerHour", "1"));
        var client = limited.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"confirm-key-{Guid.NewGuid()}");
        var body = new Features.Guilds.ConfirmGuildClaimWithKeyRequest("guild-token");

        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync(ConfirmWithKey, body, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync(ConfirmWithKey, body, ct)).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostAsync(client, Sync)).StatusCode);
    }

    [Fact]
    public async Task PlayerSyncHasItsOwnLimitAboveTheSlowOne()
    {
        var ct = TestContext.Current.CancellationToken;
        using var limited = factory.WithWebHostBuilder(builder => builder
            .UseSetting("RateLimiting:UpstreamSlowPerHour", "1")
            .UseSetting("RateLimiting:PlayerDataSyncPerHour", "3"));
        var client = limited.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"player-sync-{Guid.NewGuid()}");
        await client.GetAsync("/api/v1/account", ct);
        (await client.PutAsJsonAsync(Integration, new UpdateTacticusIntegrationRequest(FakeTacticusApi.ValidKey, null), ct))
            .EnsureSuccessStatusCode();

        Assert.All(await RepeatAsync(client, PlayerSync, 3), status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(client, PlayerSync)).StatusCode);
    }

    private async Task<DateTimeOffset?> LastAttemptedAtAsync(string subject)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var snapshotId = await db.PlayerDataSnapshots.IgnoreQueryFilters()
            .Where(entity => entity.Profile!.Subject == subject)
            .Select(entity => entity.Id)
            .SingleAsync(TestContext.Current.CancellationToken);
        return await db.TacticusIntegrations.IgnoreQueryFilters()
            .Where(entity => entity.Id == snapshotId)
            .Select(entity => entity.TacticusSyncLastAttemptedAt)
            .SingleAsync(TestContext.Current.CancellationToken);
    }
}
