using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.ShareLinks;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.ShareLinks;
using TacticusPlanner.GameDomain;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary><c>share-links</c>: the owner's read, replace and turn off, the roster precondition, the anonymous roster
/// read, its headers and rate limit, storage, and purge.</summary>
public sealed class ShareLinkEndpointTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string OwnerUrl = "/api/v1/me/share-links/roster";
    private const string SharedUrl = "/api/v1/shared/roster/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheOwnerMakesReadsAndCopiesTheSameLink()
    {
        var (owner, _, _) = await CreateSyncedClientAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(OwnerUrl, Ct)).StatusCode);

        var created = await ReplaceAsync(owner);

        Assert.Equal(ShareLinkKind.Roster, created.Kind);
        Assert.True(ShareLinkTokens.IsWellFormed(created.Token), created.Token);
        var read = await owner.GetFromJsonAsync<ShareLinkResponse>(OwnerUrl, Ct);
        Assert.Equal(created, read);
    }

    [Fact]
    public async Task AnyoneWithTheLinkReadsTheLiveRosterWithoutSigningIn()
    {
        var (owner, apiKey, _) = await CreateSyncedClientAsync();
        var link = await ReplaceAsync(owner);
        var reader = CreateAnonymousClient();

        var first = await ReadSharedAsync(reader, link.Token);
        Assert.Equal(FakeTacticusApi.PlayerName, first.PlayerName);
        Assert.Equal(first.SyncedAt, first.Roster.TakenAt);
        var unit = Assert.Single(first.Roster.Characters);
        Assert.Equal((FakeTacticusApi.CharacterUnitId, (UnitRank)12), (unit.UnitId.Value, unit.Rank));

        // The owner's roster changes in a later sync; the same link shows it.
        factory.TacticusApi.ConfigurePlayerResponse(
            apiKey, FakeTacticusApi.BuildPlayerResponse(rank: 14, lastUpdatedOn: FakeTacticusApi.LastUpdatedOnV1 + 60));
        (await owner.PostAsync("/api/v1/player-data/sync", null, Ct)).EnsureSuccessStatusCode();

        var second = await ReadSharedAsync(reader, link.Token);
        Assert.Equal((UnitRank)14, Assert.Single(second.Roster.Characters).Rank);
        Assert.True(second.SyncedAt >= first.SyncedAt);
    }

    [Fact]
    public async Task TheSharedRosterCarriesOnlyTheRosterFields()
    {
        var (owner, _, _) = await CreateSyncedClientAsync();
        var link = await ReplaceAsync(owner);

        var response = await CreateAnonymousClient().GetAsync(SharedUrl + link.Token, Ct);

        response.EnsureSuccessStatusCode();
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!.AsObject();
        Assert.Equal(["playerName", "syncedAt", "roster"], body.Select(property => property.Key));
        Assert.Equal(["takenAt", "catalogVersion", "characters", "mows"], body["roster"]!.AsObject().Select(property => property.Key));
    }

    [Fact]
    public async Task ANewLinkReplacesTheOldOneAtOnce()
    {
        var (owner, _, profileId) = await CreateSyncedClientAsync();
        var old = await ReplaceAsync(owner);

        var renewed = await ReplaceAsync(owner);

        Assert.NotEqual(old.Token, renewed.Token);
        Assert.True(renewed.CreatedAt > old.CreatedAt);
        // The response's date is the token's issue time; the row keeps its own creation time.
        using (var scope = factory.Services.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().ShareLinks
                .IgnoreQueryFilters().AsNoTracking().SingleAsync(entity => entity.ProfileId == profileId, Ct);
            Assert.Equal(renewed.CreatedAt, row.IssuedAt);
            Assert.True(row.CreatedAt < row.IssuedAt);
        }

        var reader = CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync(SharedUrl + old.Token, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(SharedUrl + renewed.Token, Ct)).StatusCode);
        Assert.Equal(renewed.Token, (await owner.GetFromJsonAsync<ShareLinkResponse>(OwnerUrl, Ct))!.Token);
    }

    [Fact]
    public async Task TurningTheLinkOffStopsItAtOnceAndIsIdempotent()
    {
        var (owner, _, _) = await CreateSyncedClientAsync();
        var link = await ReplaceAsync(owner);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(OwnerUrl, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(OwnerUrl, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CreateAnonymousClient().GetAsync(SharedUrl + link.Token, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(OwnerUrl, Ct)).StatusCode);
    }

    [Fact]
    public async Task ARosterLinkNeedsSyncedPlayerData()
    {
        var owner = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await owner.PostAsync(OwnerUrl, null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("playerDataNotSynced", (await response.ReadProblemAsync())["issueCode"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(OwnerUrl, Ct)).StatusCode);
    }

    [Fact]
    public async Task AnUnknownKindIsNotFound()
    {
        var (owner, _, _) = await CreateSyncedClientAsync();
        const string url = "/api/v1/me/share-links/teams";

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync(url, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync(url, Ct)).StatusCode);
    }

    [Fact]
    public async Task OwnerEndpointsNeedSignIn()
    {
        var anonymous = CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(OwnerUrl, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(OwnerUrl, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync(OwnerUrl, Ct)).StatusCode);
    }

    [Fact]
    public async Task OtherProfilesNeverSeeOrChangeTheOwnersLink()
    {
        var (owner, _, _) = await CreateSyncedClientAsync();
        var link = await ReplaceAsync(owner);
        var other = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(OwnerUrl, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await other.DeleteAsync(OwnerUrl, Ct)).StatusCode);

        // A signed-in reader of someone else's link sees the same roster an anonymous one does.
        Assert.Equal(FakeTacticusApi.PlayerName, (await ReadSharedAsync(other, link.Token)).PlayerName);
        Assert.Equal(link, await owner.GetFromJsonAsync<ShareLinkResponse>(OwnerUrl, Ct));
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA")]
    public async Task UnknownAndMalformedTokensAreNotFoundAndNotCacheable(string token)
    {
        var response = await CreateAnonymousClient().GetAsync(SharedUrl + token, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        AssertPublicHeaders(response);
    }

    [Fact]
    public async Task ASharedRosterIsNotCacheableAndNotIndexable()
    {
        var (owner, _, _) = await CreateSyncedClientAsync();
        var link = await ReplaceAsync(owner);

        var response = await CreateAnonymousClient().GetAsync(SharedUrl + link.Token, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPublicHeaders(response);
    }

    [Fact]
    public async Task PublicReadsAreLimitedPerClientIp()
    {
        using var limited = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ShareLinks:PublicReadsPerMinute", "2"));
        var ip = NewClientIp();
        HttpClient Reader(string forwardedFor)
        {
            var client = limited.CreateClient();
            client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.NoAuthHeader, "1");
            client.DefaultRequestHeaders.Add("X-Forwarded-For", forwardedFor);
            return client;
        }

        var url = SharedUrl + ShareLinkTokens.Mint();
        Assert.Equal(HttpStatusCode.NotFound, (await Reader(ip).GetAsync(url, Ct)).StatusCode);
        // A forged leftmost entry does not change the client the ingress appended.
        Assert.Equal(HttpStatusCode.NotFound, (await Reader($"198.51.100.9, {ip}").GetAsync(url, Ct)).StatusCode);

        var limitedResponse = await Reader(ip).GetAsync(url, Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, limitedResponse.StatusCode);
        Assert.NotNull(limitedResponse.Headers.RetryAfter);
        AssertPublicHeaders(limitedResponse);
        // Another address in the same IPv6 /64 is the same client.
        var sibling = ip[..^1] + "beef";
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Reader(sibling).GetAsync(url, Ct)).StatusCode);
        // Another client is not affected.
        Assert.Equal(HttpStatusCode.NotFound, (await Reader(NewClientIp()).GetAsync(url, Ct)).StatusCode);
    }

    [Fact]
    public async Task TheTokenIsEncryptedAtRestAndFoundByItsHash()
    {
        var (owner, _, profileId) = await CreateSyncedClientAsync();
        var link = await ReplaceAsync(owner);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var stored = await db.Database
            .SqlQuery<string>($"SELECT token AS \"Value\" FROM share_links WHERE profile_id = {profileId.Value}")
            .SingleAsync(Ct);
        Assert.StartsWith("tpenc:", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(link.Token, stored, StringComparison.Ordinal);
        var hash = await db.ShareLinks.IgnoreQueryFilters()
            .Where(entity => entity.ProfileId == profileId)
            .Select(entity => entity.TokenHash)
            .SingleAsync(Ct);
        Assert.Equal(ShareLinkTokenHash.Of(link.Token), hash);
    }

    [Fact]
    public async Task PurgeRemovesTheLinkAndItStopsResolving()
    {
        var (owner, _, profileId) = await CreateSyncedClientAsync();
        var link = await ReplaceAsync(owner);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/api/v1/account", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await CreateAnonymousClient().GetAsync(SharedUrl + link.Token, Ct)).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        Assert.False(await db.ShareLinks.IgnoreQueryFilters().AnyAsync(entity => entity.ProfileId == profileId, Ct));
    }

    private static void AssertPublicHeaders(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store");
        Assert.Equal("noindex", Assert.Single(response.Headers.GetValues("X-Robots-Tag")));
    }

    /// <summary>A documentation-range IPv6 address unique enough that tests never share a limit bucket.</summary>
    /// <summary>A client of its own: a fresh IPv6 /64, since the limit counts an IPv6 client by its /64.</summary>
    private static string NewClientIp() =>
        $"2001:db8:{Random.Shared.Next(1, 0xffff):x}:{Random.Shared.Next(1, 0xffff):x}::1";

    /// <summary>A client with no identity, from its own client IP so the public read limit of other tests does not
    /// reach it.</summary>
    private HttpClient CreateAnonymousClient()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.NoAuthHeader, "1");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", NewClientIp());
        return client;
    }

    private async Task<(HttpClient Client, string ApiKey, ProfileId ProfileId)> CreateSyncedClientAsync()
    {
        var subject = $"share-{Guid.NewGuid()}";
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory, subject);
        client.DefaultRequestHeaders.Add("X-Forwarded-For", NewClientIp());
        var apiKey = $"share-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigurePlayerResponse(apiKey, FakeTacticusApi.BuildPlayerResponse());
        (await client.PutAsJsonAsync("/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(apiKey, null), Ct))
            .EnsureSuccessStatusCode();
        (await client.PostAsync("/api/v1/player-data/sync", null, Ct)).EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileId = await db.Profiles.IgnoreQueryFilters()
            .Where(profile => profile.Subject == subject)
            .Select(profile => profile.Id)
            .SingleAsync(Ct);
        return (client, apiKey, profileId);
    }

    private static async Task<ShareLinkResponse> ReplaceAsync(HttpClient owner)
    {
        var response = await owner.PostAsync(OwnerUrl, null, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ShareLinkResponse>(Ct))!;
    }

    private static async Task<SharedRosterResponse> ReadSharedAsync(HttpClient reader, string token)
    {
        var response = await reader.GetAsync(SharedUrl + token, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SharedRosterResponse>(Ct))!;
    }
}
