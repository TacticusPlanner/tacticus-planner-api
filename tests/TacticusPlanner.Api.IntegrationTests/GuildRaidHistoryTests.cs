using System.Net;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using TacticusPlanner.TacticusApi.Models.Shared;
using Hit = TacticusPlanner.Api.IntegrationTests.GuildRaidScenario.Hit;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>The History read (<c>guild-raid-history</c>).</summary>
public sealed class GuildRaidHistoryTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string Url = "/api/v1/guild/raid/history";
    private const string Magnus = "guildBossMagnus";
    private const double Tolerance = 1e-9;

    private static readonly string[] HistoryOnly = ["history"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("")]
    [InlineData("damage=All&kills=Include")]
    [InlineData("encounters=Primes")]
    [InlineData("encounters=Boss&damage=Bomb")]
    [InlineData("bosses=guildBossAvatarMortarion:Legendary,guildBossMagnus:Legendary&kills=Include")]
    public async Task EveryFigureEqualsTheSeasonsSummary(string query)
    {
        var guild = await SeededAsync();
        var upstreamCalls = factory.TacticusApi.GuildRaidCallCount(guild.Token);

        var history = await ReadAsync(guild.Leader.Client, query);

        // Stored data only: the read makes no Tacticus API call.
        Assert.Equal(upstreamCalls, factory.TacticusApi.GuildRaidCallCount(guild.Token));
        Assert.Equal([113, 114, 115], history.Seasons.Select(season => season.Season));
        Assert.Equal([true, true, false], history.Seasons.Select(season => season.Final));
        Assert.Equal(new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero), history.Seasons[1].StartsAt);
        var compared = 0;
        foreach (var (season, index) in history.Seasons.Select((season, index) => (season, index)))
        {
            var summary = (await guild.Leader.Client.GetFromJsonAsync<GuildRaidSummaryResponse>(
                $"/api/v1/guild/raid/seasons/{season.Season}/summary?{query}", Ct))!;
            var cells = history.Players.Where(row => row.Cells[index].Pi is not null)
                .ToDictionary(row => row.Player.PlayerId, row => row.Cells[index]);
            Assert.Equal(summary.Players!.Select(player => player.Player.PlayerId).Order(), cells.Keys.Order());
            Assert.Equal((summary.Players!.Count > 0, summary.Players.Count), (season.Matched, season.RankedPlayers!.Value));
            foreach (var player in summary.Players)
            {
                Assert.Equal(player.Pi!.Value, cells[player.Player.PlayerId].Pi!.Value, Tolerance);
                Assert.Equal(player.Hits, cells[player.Player.PlayerId].Hits);
                compared++;
            }
        }

        Assert.True(compared > 0);
    }

    [Fact]
    public async Task ABossTheSeasonNeverHadIsUnmatched()
    {
        var guild = await SeededAsync();

        var history = await ReadAsync(guild.Leader.Client, $"bosses={Magnus}:Legendary");

        Assert.Equal([false, false, true], history.Seasons.Select(season => season.Matched));
        Assert.Equal([null, null, 1.0], history.Seasons.Select(season => season.Median));
    }

    [Fact]
    public async Task FormerPlayersKeepTheirRow()
    {
        var guild = await SeededAsync();

        var history = await ReadAsync(guild.Leader.Client);

        var former = history.Players.Single(row => row.Player.IsFormer);
        Assert.NotNull(former.Cells[0].Pi);
        Assert.Equal(GuildRaidHistoryCell.None, former.Cells[2]);
    }

    [Fact]
    public async Task BelowWholeGuildOnlyTheOwnRowComesBackWithoutRanks()
    {
        var guild = await SeededAsync();
        var whole = await ReadAsync(guild.Leader.Client);
        var expected = whole.Players.Single(row => !row.Player.IsCaller && !row.Player.IsFormer);

        async Task AssertOwnRowAsync()
        {
            var own = await ReadAsync(guild.Members[0].Client);
            var row = Assert.Single(own.Players);
            Assert.True(row.Player.IsCaller);
            Assert.Equal(expected.Cells.Select(cell => cell with { Rank = null }), row.Cells);
            AssertMediansOnly(whole, own);
        }

        await AssertOwnRowAsync();
        // Waiting for confirmation: the medians only.
        var pending = await ReadAsync(guild.Members[1].Client);
        Assert.Empty(pending.Players);
        AssertMediansOnly(whole, pending);

        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "own")).EnsureSuccessStatusCode();
        await AssertOwnRowAsync();

        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "none")).EnsureSuccessStatusCode();
        await AssertProblemAsync(await guild.Members[0].Client.GetAsync(Url, Ct), HttpStatusCode.Forbidden, "guildRaidAccessDenied");
    }

    [Fact]
    public async Task MembersCannotSeeAHiddenHistory()
    {
        var guild = await SeededAsync();
        var revision = (await guild.Leader.Client.GetFromJsonAsync<GuildRaidSettingsResponse>("/api/v1/guild/raid/settings", Ct))!.Revision;
        (await guild.Leader.Client.PutAsJsonAsync("/api/v1/guild/raid/settings", new
        {
            revision,
            firstPage = new { leaders = "overview", members = "yourOverview" },
            hiddenPages = new { officers = Array.Empty<string>(), members = HistoryOnly },
            privacy = new { teamMinimumPlayers = 3, showNames = false },
            defaultFilter = new { bosses = (object?)null, encounters = "All", damage = "Battle", kills = "Exclude" },
        }, Ct)).EnsureSuccessStatusCode();

        await AssertProblemAsync(await guild.Members[0].Client.GetAsync(Url, Ct), HttpStatusCode.Forbidden, "guildRaidPageHidden");
        Assert.Equal(HttpStatusCode.OK, (await guild.Members[0].Client.GetAsync("/api/v1/guild/raid/seasons/latest/summary", Ct)).StatusCode);
        Assert.NotEmpty((await ReadAsync(guild.Leader.Client)).Players);
    }

    [Fact]
    public async Task OnlyTheNewestTwelveSeasonsAreRead()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);
        foreach (var season in Enumerable.Range(100, 16))
        {
            await guild.SeedSeasonAsync(season, [new Hit(guild.Leader.TacticusUserId, 10)], final: season < 115,
                seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        }

        var history = await ReadAsync(guild.Leader.Client);

        Assert.Equal(Enumerable.Range(104, 12), history.Seasons.Select(season => season.Season));
    }

    [Theory]
    [InlineData("bosses=Mortarion")]
    [InlineData("bosses=guildBossAvatarMortarion:Godly")]
    [InlineData("encounters=Minions")]
    [InlineData("damage=5")]
    [InlineData("kills=Some")]
    public async Task AMalformedFilterIsRefused(string query)
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);

        Assert.Equal(HttpStatusCode.BadRequest, (await guild.Leader.Client.GetAsync($"{Url}?{query}", Ct)).StatusCode);
    }

    [Fact]
    public async Task AGuildWithoutSeasonsReadsEmptyLists()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);

        var history = await ReadAsync(guild.Leader.Client);

        Assert.Empty(history.Seasons);
        Assert.Empty(history.Players);
    }

    [Fact]
    public async Task UnprovisionedAndUnlinkedCallersCannotRead()
    {
        var unprovisioned = factory.CreateClient();
        unprovisioned.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"raid-history-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, (await unprovisioned.GetAsync(Url, Ct)).StatusCode);

        var (unlinked, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        await AssertProblemAsync(await unlinked.GetAsync(Url, Ct), HttpStatusCode.Conflict, "guildNotLinked");
    }

    /// <summary>A Leader, a confirmed Member and a pending Member who never hit. Season 113 has a former player, 114 a
    /// prime, a kill, a bomb and a Mythic boss, and the live 115 another Legendary boss.</summary>
    private async Task<GuildRaidScenario> SeededAsync()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER, UpstreamRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        var (leader, member) = (guild.Leader.TacticusUserId, guild.Members[0].TacticusUserId);
        await guild.SeedSeasonAsync(113, [
            new Hit(leader, 300), new Hit(member, 100), new Hit(Guid.NewGuid(), 50),
        ], final: true, seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await guild.SeedSeasonAsync(114, [
            new Hit(leader, 120), new Hit(leader, 80), new Hit(member, 100),
            new Hit(leader, 300, Rarity.Mythic), new Hit(member, 100, Rarity.Mythic),
            new Hit(leader, 5000, RemainingHp: 0),
            new Hit(member, 700, DamageType: DamageType.Bomb),
            new Hit(leader, 30, UnitId: "primeLeft:3", Encounter: EncounterType.SideBoss, EncounterIndex: 1),
            new Hit(member, 50, UnitId: "primeLeft:3", Encounter: EncounterType.SideBoss, EncounterIndex: 1),
        ], final: true, seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await guild.SeedSeasonAsync(115, [
            new Hit(member, 100), new Hit(member, 90, UnitId: $"{Magnus}:3", Set: 1), new Hit(leader, 210, UnitId: $"{Magnus}:3", Set: 1),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        return guild;
    }

    private static void AssertMediansOnly(GuildRaidHistoryResponse whole, GuildRaidHistoryResponse actual) =>
        Assert.Equal(whole.Seasons.Select(season => season with { RankedPlayers = null }), actual.Seasons);

    private static async Task<GuildRaidHistoryResponse> ReadAsync(HttpClient client, string query = "")
    {
        var response = await client.GetAsync($"{Url}?{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidHistoryResponse>(Ct))!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string issueCode)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"{issueCode}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
