using System.Net;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>The guild-wide Guild Raid settings: who reads them, who writes them, and their concurrency
/// (<c>guild-raid-settings</c>).</summary>
public sealed class GuildRaidSettingsTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string Url = "/api/v1/guild/raid/settings";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewGuildReadsTheDefaultsWhateverTheCallersAccess()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER, UpstreamRole.MEMBER);
        var (pending, none) = (guild.Members[0], guild.Members[1]);
        await guild.ConfirmAsync(none);
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "none")).EnsureSuccessStatusCode();

        foreach (var client in new[] { guild.Leader.Client, pending.Client, none.Client })
        {
            var settings = await ReadAsync(client);
            Assert.Equal(new GuildRaidFirstPage(GuildRaidPage.Overview, GuildRaidPage.YourOverview), settings.FirstPage);
            // Officers see every page; the guild Overview is hidden from Members until a leader shows it.
            Assert.Empty(settings.HiddenPages.Officers);
            Assert.Equal([GuildRaidPage.Overview], settings.HiddenPages.Members);
            Assert.Equal(new GuildRaidPrivacy(3, false), settings.Privacy);
            Assert.Equal(
                new GuildRaidDefaultFilter(null, GuildRaidEncounterFilter.All, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude),
                settings.DefaultFilter);
            // The access save above is a save of the settings, so the revision moved; every other value is a default.
            Assert.Equal(1L, settings.Revision);
        }

        // The page ids go out in camel case, as the contract lists them.
        var json = await (await guild.Leader.Client.GetAsync(Url, Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"members\":\"yourOverview\"", json);
        Assert.Contains("\"bosses\":null", json);
    }

    [Fact]
    public async Task ALeaderSavesAndEveryoneReadsTheChoice()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);
        var pending = guild.Members[0];
        var leaderPlayer = await GuildTestHelpers.PlayerOfAsync(guild.Leader.Client, guild.Leader.TacticusUserId);

        var response = await SaveAsync(guild.Leader.Client, Body(0, members: "loops", encounters: "All",
            bosses: [new { bossId = "guildBossMagnus", difficulty = "Mythic" }],
            hidden: Hidden("loops", "loops,damage"), privacy: new { teamMinimumPlayers = 1, showNames = true }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<GuildRaidSettingsResponse>(Ct))!;
        Assert.Equal(1L, saved.Revision);
        Assert.NotNull(saved.UpdatedAt);
        Assert.Equal(leaderPlayer.PlayerId, saved.UpdatedBy!.PlayerId);
        // The label guildmates already see: a pending member reads the same one.
        Assert.NotNull(saved.UpdatedBy.Label);

        var read = await ReadAsync(pending.Client);
        Assert.Equal(GuildRaidPage.Loops, read.FirstPage.Members);
        // Stored and read back in rail order, whatever order they were sent in.
        Assert.Equal([GuildRaidPage.Loops], read.HiddenPages.Officers);
        Assert.Equal([GuildRaidPage.Damage, GuildRaidPage.Loops], read.HiddenPages.Members);
        Assert.Equal(new GuildRaidPrivacy(1, true), read.Privacy);
        Assert.Equal(GuildRaidEncounterFilter.All, read.DefaultFilter.Encounters);
        Assert.Equal([new GuildRaidBossPick("guildBossMagnus", GuildRaidDifficulty.Mythic)], read.DefaultFilter.Bosses);
        Assert.Equal((1L, leaderPlayer.PlayerId, saved.UpdatedBy.Label), (read.Revision, read.UpdatedBy!.PlayerId, read.UpdatedBy.Label));

        // A save of the same values is still a save: the revision moves on.
        var again = await SaveAsync(guild.Leader.Client, Body(1, members: "loops", encounters: "All",
            bosses: [new { bossId = "guildBossMagnus", difficulty = "Mythic" }]));
        Assert.Equal(2L, (await again.Content.ReadFromJsonAsync<GuildRaidSettingsResponse>(Ct))!.Revision);
    }

    [Fact]
    public async Task ASecondSaveOfTheSameRevisionConflicts()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(guild.Leader.Client, Body(0, members: "damage"))).StatusCode);
        await AssertProblemAsync(await SaveAsync(guild.Leader.Client, Body(0, members: "loops")),
            HttpStatusCode.Conflict, "concurrency");
        await AssertProblemAsync(await SaveAsync(guild.Leader.Client, Body(7, members: "loops")),
            HttpStatusCode.Conflict, "concurrency");

        Assert.Equal((GuildRaidPage.Damage, 1L),
            ((await ReadAsync(guild.Leader.Client)).FirstPage.Members, (await ReadAsync(guild.Leader.Client)).Revision));
    }

    [Fact]
    public async Task ARosterSyncBetweenReadAndSaveDoesNotFailTheSave()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);
        var read = await ReadAsync(guild.Leader.Client);

        await guild.SyncAsync();

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(guild.Leader.Client, Body(read.Revision, members: "damage"))).StatusCode);
    }

    [Fact]
    public async Task OnlyConfirmedLeadersSave()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER, UpstreamRole.CO_LEADER);
        var (officer, coLeader) = (guild.Members[0], guild.Members[1]);
        await guild.ConfirmAsync(officer);

        await AssertProblemAsync(await SaveAsync(officer.Client, Body(0)), HttpStatusCode.Forbidden, "guildVerificationRequired");
        await AssertProblemAsync(await SaveAsync(coLeader.Client, Body(0)), HttpStatusCode.Forbidden, "guildVerificationRequired");
        Assert.Equal(0L, (await ReadAsync(officer.Client)).Revision);

        await guild.ConfirmAsync(coLeader);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(coLeader.Client, Body(0))).StatusCode);
    }

    [Fact]
    public async Task InvalidSettingsStoreNothing()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);
        var client = guild.Leader.Client;
        var pair = new { bossId = "guildBossMagnus", difficulty = "Mythic" };
        object[] invalid =
        [
            new { firstPage = new { leaders = "overview", members = "overview" }, defaultFilter = Filter() },
            new { revision = 0, defaultFilter = Filter() },
            new { revision = 0, firstPage = new { leaders = "overview" }, defaultFilter = Filter() },
            new { revision = 0, firstPage = new { leaders = "overview", members = "everywhere" }, defaultFilter = Filter() },
            new { revision = 0, firstPage = new { leaders = "overview", members = "overview" } },
            new { revision = 0, firstPage = new { leaders = "overview", members = "overview" }, defaultFilter = Filter() },
            Body(0, hidden: new { officers = Array.Empty<string>() }),
            Body(0, hidden: Hidden("loops,loops", "")),
            Body(0, hidden: Hidden("nowhere", "")),
            Body(0, hidden: Hidden("", "yourOverview")),
            new { revision = 0, firstPage = new { leaders = "overview", members = "overview" }, hiddenPages = Hidden("", ""),
                defaultFilter = Filter() },
            Body(0, privacy: new { teamMinimumPlayers = 3 }),
            Body(0, privacy: new { showNames = true }),
            Body(0, privacy: new { teamMinimumPlayers = 0, showNames = false }),
            Body(0, privacy: new { teamMinimumPlayers = 11, showNames = false }),
            Body(0, encounters: "Some"),
            new { revision = 0, firstPage = new { leaders = "overview", members = "overview" },
                defaultFilter = new { encounters = "Boss", damage = "Battle" } },
            Body(0, bosses: []),
            Body(0, bosses: [.. Enumerable.Range(0, 41).Select(index => new { bossId = $"boss{index}", difficulty = "Mythic" })]),
            Body(0, bosses: [pair, pair]),
            Body(0, bosses: [new { bossId = " ", difficulty = "Mythic" }]),
            Body(0, bosses: [new { bossId = "guildBossMagnus", difficulty = "Hard" }]),
        ];

        foreach (var body in invalid)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(client, body)).StatusCode);
        }

        Assert.Equal(0L, (await ReadAsync(client)).Revision);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(client, Body(0, bosses: [
            .. Enumerable.Range(0, 40).Select(index => new { bossId = $"boss{index}", difficulty = "Mythic" })]))).StatusCode);
    }

    [Fact]
    public async Task UnprovisionedAndUnlinkedCallersCannotRead()
    {
        var unprovisioned = factory.CreateClient();
        unprovisioned.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"raid-settings-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, (await unprovisioned.GetAsync(Url, Ct)).StatusCode);

        var (unlinked, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        await AssertProblemAsync(await unlinked.GetAsync(Url, Ct), HttpStatusCode.Conflict, "guildNotLinked");
        await AssertProblemAsync(await SaveAsync(unlinked, Body(0)), HttpStatusCode.Conflict, "guildNotLinked");
    }

    private static object Filter(string encounters = "Boss", object[]? bosses = null) =>
        new { bosses, encounters, damage = "Battle", kills = "Exclude" };

    /// <summary>Hidden pages from comma-separated page ids per role group.</summary>
    private static object Hidden(string officers, string members) => new
    {
        officers = officers.Split(',', StringSplitOptions.RemoveEmptyEntries),
        members = members.Split(',', StringSplitOptions.RemoveEmptyEntries),
    };

    private static object Body(
        long revision, string members = "yourOverview", string encounters = "Boss", object[]? bosses = null, object? hidden = null,
        object? privacy = null) =>
        new
        {
            revision,
            firstPage = new { leaders = "overview", members },
            hiddenPages = hidden ?? Hidden("", ""),
            privacy = privacy ?? new { teamMinimumPlayers = 3, showNames = false },
            defaultFilter = Filter(encounters, bosses),
        };

    private static async Task<GuildRaidSettingsResponse> ReadAsync(HttpClient client)
    {
        var response = await client.GetAsync(Url, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidSettingsResponse>(Ct))!;
    }

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, object body) => client.PutAsJsonAsync(Url, body, Ct);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string issueCode)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"{issueCode}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
