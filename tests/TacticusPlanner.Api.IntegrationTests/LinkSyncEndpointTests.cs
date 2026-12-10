using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.LinkSync;
using TacticusPlanner.Api.Features.PlayerDataOverrides;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.IntegrationTests;

public sealed class LinkSyncEndpointTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string Path = "/api/v1/link/sync";
    private const string IncursionPath = "/api/v1/player-data-overrides/incursions-progress";
    private const string BattlePath = "/api/v1/player-data-overrides/battle-progress";
    private const string OnslaughtPath = "/api/v1/player-data-overrides/onslaught-progress";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset FileTime = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    private (string MowId, int Tier, int NodeIndex, string BattleId) IncursionBattle(int skip = 0)
    {
        var catalog = factory.Services.GetRequiredService<IGameCatalogProvider>().Current;
        var incursion = catalog.IncursionViews[skip];
        var tier = incursion.Tiers[0];
        var node = tier.Nodes.First(candidate => candidate.Kind == "battle");
        return (incursion.MowId, tier.Index, node.Index, node.BattleId!);
    }

    private (string Id, int Index) CampaignBattleWithLightning(int skip = 0)
    {
        var catalog = factory.Services.GetRequiredService<IGameCatalogProvider>().Current;
        var battle = catalog.CampaignBattlesByGroup["campaign1"]
            .Where(candidate => candidate.LightningVictoryTurns is not null).Skip(skip).First();
        return (battle.Id, battle.BattleIndex);
    }

    private static LinkSyncRequest Request(LinkSyncSections sections, DateTimeOffset? fileWrittenAt = null) =>
        new(1, "link", "0.1.0", fileWrittenAt ?? FileTime, sections);

    [Fact]
    public async Task GetIsNoContentBeforeTheFirstSync()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await client.GetAsync(Path, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task IncursionSyncReplacesOnlyTheSyncedMows()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var synced = IncursionBattle();
        var kept = IncursionBattle(skip: 1);
        var initial = await client.GetFromJsonAsync<IncursionProgressOverridesResponse>(IncursionPath, Ct);
        (await client.PutAsJsonAsync(IncursionPath, new UpdateIncursionProgressRequest(
            [new(synced.MowId, synced.Tier, synced.BattleId, 1), new(kept.MowId, kept.Tier, kept.BattleId, 2)],
            initial!.Revision), Ct)).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync(Path, Request(new(
            new LinkIncursionSection("h1", [
                new(synced.MowId, [new(synced.Tier, [new(synced.NodeIndex, 3)])]),
                new("notYetInCatalog", [new(0, [new(0, 3)])]),
            ]),
            null,
            null)), Ct);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var result = await response.Content.ReadFromJsonAsync<LinkSyncResponse>(Ct);
        Assert.Equal(new LinkSyncSectionResult("updated", 1, 1), result!.Sections.Incursion);
        Assert.Null(result.Sections.Campaigns);
        var progress = await client.GetFromJsonAsync<IncursionProgressOverridesResponse>(IncursionPath, Ct);
        Assert.Contains(progress!.Battles, battle => battle.MowId == synced.MowId && battle.Stars == 3);
        Assert.Contains(progress.Battles, battle => battle.MowId == kept.MowId && battle.Stars == 2);
        Assert.Equal(2, progress.Battles.Count);
    }

    [Fact]
    public async Task CampaignSyncKeepsRecordsSparseAndEventRecordsUntouched()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var twoMedals = CampaignBattleWithLightning();
        var missedLightning = CampaignBattleWithLightning(skip: 1);
        var full = CampaignBattleWithLightning(skip: 2);
        var initial = await client.GetFromJsonAsync<BattleProgressOverridesResponse>(BattlePath, Ct);
        (await client.PutAsJsonAsync(BattlePath, new UpdateBattleProgressRequest(
            [new(full.Id, 1, null, null), new("AMS01", 2, null, null)], initial!.Revision), Ct)).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync(Path, Request(new(
            null,
            new LinkCampaignsSection("c1", [
                new("campaign1", [
                    new(twoMedals.Index, 2, true),
                    new(missedLightning.Index, 3, false),
                    new(full.Index, 3, true),
                ]),
            ]),
            null)), Ct);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var battles = (await client.GetFromJsonAsync<BattleProgressOverridesResponse>(BattlePath, Ct))!.Battles;
        Assert.Equal(3, battles.Count);
        Assert.Contains(battles, battle => battle.BattleId == twoMedals.Id && battle.Medals == 2);
        Assert.Contains(battles, battle => battle.BattleId == missedLightning.Id && battle.LightningVictory == false);
        Assert.Contains(battles, battle => battle.BattleId == "AMS01" && battle.Medals == 2);
        Assert.DoesNotContain(battles, battle => battle.BattleId == full.Id);
    }

    [Fact]
    public async Task OnslaughtSyncSetsTheListedAlliances()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await client.PostAsJsonAsync(Path, Request(new(
            null, null, new LinkOnslaughtSection("o1", [new("Imperial", 18), new("Chaos", 19)]))), Ct);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var onslaught = await client.GetFromJsonAsync<OnslaughtProgressResponse>(OnslaughtPath, Ct);
        Assert.Equal(new OnslaughtAllianceProgressResponse(OnslaughtSector.Diamond, 3, true), onslaught!.Imperial);
        Assert.Equal(new OnslaughtAllianceProgressResponse(OnslaughtSector.Adamantine, 1, true), onslaught.Chaos);
        Assert.False(onslaught.Xenos.IsSet);
    }

    [Fact]
    public async Task SameAndOlderFilesWriteNothing()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var sections = new LinkSyncSections(null, null, new LinkOnslaughtSection("o1", [new("Xenos", 4)]));
        var first = await (await client.PostAsJsonAsync(Path, Request(sections), Ct))
            .Content.ReadFromJsonAsync<LinkSyncResponse>(Ct);

        var same = await (await client.PostAsJsonAsync(Path, Request(sections), Ct))
            .Content.ReadFromJsonAsync<LinkSyncResponse>(Ct);
        var older = await (await client.PostAsJsonAsync(Path, Request(
            new(null, null, new LinkOnslaughtSection("o0", [new("Xenos", 1)])), FileTime.AddHours(-1)), Ct))
            .Content.ReadFromJsonAsync<LinkSyncResponse>(Ct);

        Assert.Equal("unchanged", same!.Sections.Onslaught!.Status);
        Assert.Equal("olderThanLastSync", older!.Sections.Onslaught!.Status);
        Assert.Equal(first!.Revision, older.Revision);
        var onslaught = await client.GetFromJsonAsync<OnslaughtProgressResponse>(OnslaughtPath, Ct);
        Assert.Equal(OnslaughtSector.Iron, onslaught!.Xenos.Sector);

        var state = await client.GetFromJsonAsync<LinkSyncStateResponse>(Path, Ct);
        Assert.Equal(("link", "0.1.0", FileTime), (state!.Source, state.LinkVersion, state.FileWrittenAt));
        var section = Assert.Single(state.Sections);
        Assert.Equal(("onslaught", "o1"), (section.Name, section.Hash));
    }

    [Theory]
    [InlineData("""{"contractVersion":2,"source":"link","fileWrittenAt":"2026-12-10T15:00:00Z","sections":{}}""")]
    [InlineData("""{"contractVersion":1,"source":"other","fileWrittenAt":"2026-12-10T15:00:00Z","sections":{}}""")]
    [InlineData("""{"contractVersion":1,"source":"link","fileWrittenAt":"2026-12-10T15:00:00Z","sections":{"campaigns":{"hash":"h","groups":[{"groupId":"campaign1","battles":[{"battleIndex":0,"stars":4,"lightningVictory":true}]}]}}}""")]
    [InlineData("""{"contractVersion":1,"source":"link","fileWrittenAt":"2026-12-10T15:00:00Z","sections":{"onslaught":{"hash":"h","alliances":[{"alliance":"Necrons","highestUnlockedTier":3}]}}}""")]
    [InlineData("""{"contractVersion":1,"source":"link","fileWrittenAt":"2026-12-10T15:00:00Z","sections":{"onslaught":{"hash":"h","alliances":[{"alliance":"Imperial","highestUnlockedTier":22}]}}}""")]
    [InlineData("""{"contractVersion":1,"source":"link","fileWrittenAt":"2026-12-10T15:00:00Z","sections":{"onslaught":{"hash":"h","alliances":[{"alliance":"Imperial","highestUnlockedTier":3},{"alliance":"imperial","highestUnlockedTier":4}]}}}""")]
    public async Task MalformedRequestsAreRejected(string body)
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await client.SendRawJsonAsync(HttpMethod.Post, Path, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TheSyncStateIsPurgedWithTheAccount()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        (await client.PostAsJsonAsync(Path, Request(new(
            null, null, new LinkOnslaughtSection("o1", [new("Imperial", 2)]))), Ct)).EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
            Assert.NotEmpty(await db.LinkSyncStates.IgnoreQueryFilters().ToListAsync(Ct));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/v1/account", Ct)).StatusCode);

        using var after = factory.Services.CreateScope();
        var afterDb = after.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileIds = await afterDb.Profiles.IgnoreQueryFilters().Select(profile => profile.Id).ToListAsync(Ct);
        Assert.All(
            await afterDb.LinkSyncStates.IgnoreQueryFilters().ToListAsync(Ct),
            state => Assert.Contains(state.Id, profileIds));
    }
}
