using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>A season's boss and prime modifiers: who reads them, who changes them, and the merge
/// (<c>guild-raid-settings</c>).</summary>
public sealed class GuildRaidModifierTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const int Season = 114;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(object season) => $"/api/v1/guild/raid/seasons/{season}/modifiers";

    [Fact]
    public async Task LatestListsTheSeasonsEncountersWithTheStoredText()
    {
        var (guild, member, _) = await GuildAsync();
        await guild.SeedSeasonAsync(Season - 1, [], final: true);
        var boss = Encounters().First(item => item.Difficulty == GuildRaidDifficulty.Legendary && item.Set == 2
            && item.EncounterType == GuildRaidEncounterType.Boss);
        (await SaveAsync(guild.Leader.Client, Season, Change(boss, "+50% crit damage"))).EnsureSuccessStatusCode();

        var read = await ReadAsync(member.Client, "latest");

        Assert.Equal(Season, read.Season);
        Assert.Equal(Encounters().Select(item => (item.Difficulty, item.Set, item.EncounterIndex, item.EncounterType, item.UnitSetId)),
            read.Encounters.Select(item => (item.Difficulty, item.Set, item.EncounterIndex, item.EncounterType, item.UnitSetId)));
        Assert.Equal("+50% crit damage", read.Encounters.Single(item => Same(item, boss)).Text);
        Assert.All(read.Encounters.Where(item => !Same(item, boss)), item => Assert.Null(item.Text));
        // Texts are per season: the previous one has none.
        Assert.All((await ReadAsync(member.Client, Season - 1)).Encounters, item => Assert.Null(item.Text));
    }

    [Fact]
    public async Task NoAccessAndUnknownSeasonsAreRefused()
    {
        var (guild, member, _) = await GuildAsync();
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "none")).EnsureSuccessStatusCode();

        await AssertProblemAsync(await member.Client.GetAsync(Url(Season), Ct), HttpStatusCode.Forbidden, "guildRaidAccessDenied");
        await AssertProblemAsync(await guild.Leader.Client.GetAsync(Url(99), Ct), HttpStatusCode.NotFound, "guildRaidSeasonNotFound");
        await AssertProblemAsync(await SaveAsync(guild.Leader.Client, 99, Change(Encounters()[0], "x")),
            HttpStatusCode.NotFound, "guildRaidSeasonNotFound");
        Assert.Equal(HttpStatusCode.BadRequest, (await guild.Leader.Client.GetAsync(Url("newest"), Ct)).StatusCode);

        var empty = await GuildRaidScenario.CreateAsync(factory);
        await AssertProblemAsync(await empty.Leader.Client.GetAsync(Url("latest"), Ct), HttpStatusCode.NotFound, "guildRaidSeasonNotFound");
    }

    [Fact]
    public async Task ACoLeaderSetsATrimmedTextAndTheRestStays()
    {
        var (guild, _, coLeader) = await GuildAsync();
        var (boss, prime) = (Encounters()[0], Encounters()[1]);
        (await SaveAsync(guild.Leader.Client, Season, Change(prime, "Bombs only"))).EnsureSuccessStatusCode();

        var response = await SaveAsync(coLeader.Client, Season, Change(boss, " +50% crit damage "));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<GuildRaidModifiersResponse>(Ct))!;
        Assert.Equal("+50% crit damage", saved.Encounters.Single(item => Same(item, boss)).Text);
        Assert.Equal("Bombs only", saved.Encounters.Single(item => Same(item, prime)).Text);

        // A blank text clears that encounter only.
        var cleared = (await (await SaveAsync(coLeader.Client, Season, Change(prime, "  "))).Content
            .ReadFromJsonAsync<GuildRaidModifiersResponse>(Ct))!;
        Assert.Null(cleared.Encounters.Single(item => Same(item, prime)).Text);
        Assert.Equal("+50% crit damage", cleared.Encounters.Single(item => Same(item, boss)).Text);
    }

    [Fact]
    public async Task ATextShowsOnlyOnTheUnitItWasWrittenFor()
    {
        var (guild, _, _) = await GuildAsync();
        var boss = Encounters()[0];
        var text = $"Only for this boss {Guid.NewGuid():N}"[..40];
        (await SaveAsync(guild.Leader.Client, Season, Change(boss, text))).EnsureSuccessStatusCode();

        // As if the season's configuration had changed and another unit now held the position.
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().GuildRaidModifiers
                .Where(modifier => modifier.Text == text)
                .ExecuteUpdateAsync(setters => setters.SetProperty(modifier => modifier.UnitSetId, "anotherUnit"), Ct);
        }

        Assert.Null((await ReadAsync(guild.Leader.Client, Season)).Encounters.Single(item => Same(item, boss)).Text);
    }

    [Fact]
    public async Task TwoLeadersOnTwoEncountersKeepBothTexts()
    {
        var (guild, member, coLeader) = await GuildAsync();
        var (boss, left) = (Encounters()[0], Encounters()[1]);

        (await SaveAsync(guild.Leader.Client, Season, Change(boss, "Boss text"))).EnsureSuccessStatusCode();
        (await SaveAsync(coLeader.Client, Season, Change(left, "Left prime text"))).EnsureSuccessStatusCode();
        // On the same encounter the later save wins.
        (await SaveAsync(guild.Leader.Client, Season, Change(left, "Later text"))).EnsureSuccessStatusCode();

        var read = await ReadAsync(member.Client, Season);
        Assert.Equal(("Boss text", "Later text"),
            (read.Encounters.Single(item => Same(item, boss)).Text, read.Encounters.Single(item => Same(item, left)).Text));
    }

    [Fact]
    public async Task InvalidChangesStoreNothing()
    {
        var (guild, member, _) = await GuildAsync();
        var boss = Encounters()[0];
        var epicBoss = Catalog().Tiers.Single(tier => tier.Tier == (int)GuildRaidDifficulty.Epic).Sets[0].Encounters[0];
        object[] invalid =
        [
            new { modifiers = Array.Empty<object>() },
            new { },
            Body(Change(boss, "a"), Change(boss, "b")),
            Body(Change(boss, new string('x', 61))),
            Body(Change(boss, "line\nbreak")),
            Body(new { difficulty = "Epic", set = 0, encounterIndex = epicBoss.EncounterIndex, text = "x" }),
            Body(new { difficulty = boss.Difficulty.ToString(), set = boss.Set, encounterIndex = 9, text = "x" }),
            Body(new { set = boss.Set, encounterIndex = boss.EncounterIndex, text = "x" }),
        ];

        foreach (var body in invalid)
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await guild.Leader.Client.PutAsJsonAsync(Url(Season), body, Ct)).StatusCode);
        }

        Assert.All((await ReadAsync(member.Client, Season)).Encounters, item => Assert.Null(item.Text));
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(guild.Leader.Client, Season, Change(boss, new string('x', 60)))).StatusCode);
    }

    [Fact]
    public async Task MembersCannotChangeModifiers()
    {
        var (guild, member, _) = await GuildAsync();
        await AssertProblemAsync(await SaveAsync(member.Client, Season, Change(Encounters()[0], "x")),
            HttpStatusCode.Forbidden, "guildVerificationRequired");
    }

    /// <summary>A guild with season <see cref="Season"/> stored, a confirmed Member and a confirmed Co-Leader.</summary>
    private async Task<(GuildRaidScenario Guild, GuildRaidScenario.Account Member, GuildRaidScenario.Account CoLeader)> GuildAsync()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER, UpstreamRole.CO_LEADER);
        await guild.ConfirmAsync(guild.Members[0]);
        await guild.ConfirmAsync(guild.Members[1]);
        await guild.SeedSeasonAsync(Season, []);
        return (guild, guild.Members[0], guild.Members[1]);
    }

    private GameCatalog.Models.GameCatalogRaidBossSeasonView Catalog() =>
        factory.Services.GetRequiredService<IGameCatalogProvider>().Current.RaidBossesView.Seasons["guild_boss_season_config_1"];

    private IReadOnlyList<GuildRaidEncounterPosition> Encounters() => GuildRaidEncounters.LegendaryAndMythic(Catalog());

    private static bool Same(GuildRaidEncounterModifier item, GuildRaidEncounterPosition encounter) =>
        (item.Difficulty, item.Set, item.EncounterIndex) == (encounter.Difficulty, encounter.Set, encounter.EncounterIndex);

    private static object Change(GuildRaidEncounterPosition encounter, string text) =>
        new { difficulty = encounter.Difficulty.ToString(), set = encounter.Set, encounterIndex = encounter.EncounterIndex, text };

    private static object Body(params object[] changes) => new { modifiers = changes };

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, object season, params object[] changes) =>
        client.PutAsJsonAsync(Url(season), Body(changes), Ct);

    private static async Task<GuildRaidModifiersResponse> ReadAsync(HttpClient client, object season)
    {
        var response = await client.GetAsync(Url(season), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidModifiersResponse>(Ct))!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string issueCode)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"{issueCode}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
