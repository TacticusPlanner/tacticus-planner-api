using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Persistence;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using Hit = TacticusPlanner.Api.IntegrationTests.GuildRaidScenario.Hit;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>The Tokens read (<c>guild-raid-tokens</c>).</summary>
public sealed class GuildRaidTokensTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string Url = "/api/v1/guild/raid/tokens";

    private static readonly string[] TokensOnly = ["tokens"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WholeGuildReadsEveryRowWithLiveZerosAndFinalAverages()
    {
        var (guild, _) = await SeededAsync();
        var upstreamCalls = factory.TacticusApi.GuildRaidCallCount(guild.Token);

        var tokens = await ReadAsync(guild.Members[0].Client);

        // Stored data only: the read makes no Tacticus API call.
        Assert.Equal(upstreamCalls, factory.TacticusApi.GuildRaidCallCount(guild.Token));
        Assert.Equal([113, 114], tokens.Seasons.Select(season => season.Season));
        Assert.Equal([true, false], tokens.Seasons.Select(season => season.Final));
        // Season 114 starts 2026-10-21T10:00Z + 2 × 14 days; 2 tokens a day over its 14 days is the default 28.
        Assert.Equal(new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero), tokens.Seasons[1].StartsAt);
        Assert.All(tokens.Seasons, season => Assert.Equal((14, 28), (season.TokenDays!.Value, season.TokensPerSeason)));

        // Every roster member (the pending one too) and the former member.
        Assert.Equal(5, tokens.Players.Count);
        var leader = RowOf(tokens, await PlayerIdAsync(guild, guild.Leader));
        // The killing blow spends a token like any battle hit; the bomb is a bomb.
        Assert.Equal([new(3, 1), new(2, 0)], leader.Cells);
        Assert.Equal((3.0, 1.0), (leader.AverageTokens!.Value, leader.AverageBombs!.Value));
        var officer = RowOf(tokens, await PlayerIdAsync(guild, guild.Members[0]));
        Assert.True(officer.Player.IsCaller);
        // On the roster without a hit: nothing recorded in the final season, 0 in the live one, no average yet.
        Assert.Equal([GuildRaidTokensCell.None, new(0, 0)], officer.Cells);
        Assert.Null(officer.AverageTokens);
        var formerRow = tokens.Players.Single(row => row.Player.IsFormer);
        Assert.Equal([new(2, 0), GuildRaidTokensCell.None], formerRow.Cells);

        // 113: the Leader's 3 and the former member's 2. 114: the Leader's 2, the Member's 1 and two current members' 0.
        Assert.Equal([new(2.5, 0.5), new GuildRaidTokensAverage(0.75, 0)], tokens.Guild.Cells);
        Assert.Equal((2.5, 0.5), (tokens.Guild.AverageTokens!.Value, tokens.Guild.AverageBombs!.Value));
    }

    [Fact]
    public async Task ARosterMemberWithoutAPlayerRecordStillHasARow()
    {
        var (guild, _) = await SeededAsync();
        var expected = await ReadAsync(guild.Members[0].Client);
        // As when the roster save succeeded but recording its players failed: the pending Member, who never hit, has
        // no guild player.
        await using (var db = factory.Services.CreateScope().ServiceProvider.GetRequiredService<PlannerDbContext>())
        {
            var stored = await db.Guilds.Include(entity => entity.Members).SingleAsync(entity => entity.Tag == guild.Tag, Ct);
            var hash = stored.Members.Single(member => Guid.Parse(member.TacticusUserId.Value) == guild.Members[2].TacticusUserId)
                .TacticusUserIdHash!.Value;
            var deleted = await db.GuildPlayers
                .Where(player => player.GuildId == stored.Id && player.TacticusUserIdHash == hash)
                .ExecuteDeleteAsync(Ct);
            Assert.Equal(1, deleted);
        }

        var tokens = await ReadAsync(guild.Members[0].Client);

        // The read records them again: the same five rows, and the live season still counts their 0.
        Assert.Equal(5, tokens.Players.Count);
        AssertSameGuildRow(expected, tokens);
    }

    [Fact]
    public async Task BelowWholeGuildTheCallerSeesTheirRowAndTheGuildRow()
    {
        var (guild, _) = await SeededAsync();
        var whole = await ReadAsync(guild.Members[0].Client);

        var member = await ReadAsync(guild.Members[1].Client);
        var row = Assert.Single(member.Players);
        Assert.True(row.Player.IsCaller);
        Assert.Equal([GuildRaidTokensCell.None, new(1, 0)], row.Cells);
        AssertSameGuildRow(whole, member);

        // Waiting for confirmation: the guild row only.
        var pending = await ReadAsync(guild.Members[2].Client);
        Assert.Empty(pending.Players);
        AssertSameGuildRow(whole, pending);

        // Own hits only: the caller's row and the guild row.
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "own", "ownAndAggregates")).EnsureSuccessStatusCode();
        var own = await ReadAsync(guild.Members[0].Client);
        Assert.True(Assert.Single(own.Players).Player.IsCaller);
        AssertSameGuildRow(whole, own);
    }

    [Fact]
    public async Task NoAccessAndAHiddenPageAnswer403()
    {
        var (guild, _) = await SeededAsync();

        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "none")).EnsureSuccessStatusCode();
        await AssertProblemAsync(await guild.Members[1].Client.GetAsync(Url, Ct), HttpStatusCode.Forbidden, "guildRaidAccessDenied");

        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "ownAndAggregates")).EnsureSuccessStatusCode();
        var revision = (await guild.Leader.Client.GetFromJsonAsync<GuildRaidSettingsResponse>("/api/v1/guild/raid/settings", Ct))!.Revision;
        (await guild.Leader.Client.PutAsJsonAsync("/api/v1/guild/raid/settings", new
        {
            revision,
            firstPage = new { leaders = "overview", members = "yourOverview" },
            hiddenPages = new { officers = Array.Empty<string>(), members = TokensOnly },
            privacy = new { teamMinimumPlayers = 3, showNames = false },
            defaultFilter = new { bosses = (object?)null, encounters = "All", damage = "Battle", kills = "Exclude" },
        }, Ct)).EnsureSuccessStatusCode();

        await AssertProblemAsync(await guild.Members[1].Client.GetAsync(Url, Ct), HttpStatusCode.Forbidden, "guildRaidPageHidden");
        // Every page shares the summary, so it stays open.
        Assert.Equal(HttpStatusCode.OK, (await guild.Members[1].Client.GetAsync("/api/v1/guild/raid/seasons/latest/summary", Ct)).StatusCode);
        // Leaders see every page.
        Assert.Equal(5, (await ReadAsync(guild.Leader.Client)).Players.Count);
        Assert.Equal(5, (await ReadAsync(guild.Members[0].Client)).Players.Count);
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

        var tokens = await ReadAsync(guild.Leader.Client);

        Assert.Equal(Enumerable.Range(104, 12), tokens.Seasons.Select(season => season.Season));
    }

    [Fact]
    public async Task AGuildWithoutSeasonsReadsAnEmptyTable()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);

        var tokens = await ReadAsync(guild.Members[0].Client);

        Assert.Empty(tokens.Seasons);
        Assert.Empty(tokens.Guild.Cells);
        // Without a stored season there is no column, so not even a current member has a row.
        Assert.Empty(tokens.Players);
    }

    [Fact]
    public async Task UnprovisionedAndUnlinkedCallersCannotRead()
    {
        var unprovisioned = factory.CreateClient();
        unprovisioned.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"raid-tokens-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, (await unprovisioned.GetAsync(Url, Ct)).StatusCode);

        var (unlinked, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        await AssertProblemAsync(await unlinked.GetAsync(Url, Ct), HttpStatusCode.Conflict, "guildNotLinked");
    }

    /// <summary>A Leader, a confirmed Officer, a confirmed Member and a pending Member. Season 113 (final): the Leader's
    /// 3 battle hits (one a killing blow) and a bomb, and a former member's 2. Season 114 (live): the Leader's 2 and
    /// the confirmed Member's 1. The Officer and the pending Member never hit.</summary>
    [Fact]
    public async Task ASummarisedSeasonKeepsItsCells()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        var leader = guild.Leader.TacticusUserId;
        await guild.SeedSeasonAsync(112, [
            .. Enumerable.Range(0, 27).Select(index => new Hit(leader, 100 + index, RemainingHp: index == 0 ? 0 : 1)),
            .. Enumerable.Range(0, 4).Select(_ => new Hit(leader, 500, DamageType: DamageType.Bomb)),
        ], final: true);
        await guild.SeedSeasonAsync(113, [new Hit(leader, 100)], final: true);
        await guild.SeedSeasonAsync(114, [new Hit(leader, 100)]);
        var before = await guild.Leader.Client.GetStringAsync(Url, Ct);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
            var guildId = await db.Guilds.Where(entity => entity.Tag == guild.Tag).Select(entity => entity.Id).SingleAsync(Ct);
            await scope.ServiceProvider.GetRequiredService<GuildRaidSeasonSummarizer>().RunIfDueAsync(guildId, Ct);
            Assert.Equal(
                GuildRaidSeasonDetail.Summary,
                await db.GuildRaidSeasons.Where(season => season.GuildId == guildId && season.SeasonNumber == 112)
                    .Select(season => season.Detail).SingleAsync(Ct));
        }

        var tokens = await ReadAsync(guild.Leader.Client);
        Assert.Equal(new GuildRaidTokensCell(27, 4), Assert.Single(tokens.Players).Cells[0]);
        Assert.Equal(before, await guild.Leader.Client.GetStringAsync(Url, Ct));
    }

    [Fact]
    public async Task ALoadableSeasonIsNotAColumn()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(114, [new Hit(guild.Leader.TacticusUserId, 100)], final: true);
        await guild.SeedSeasonAsync(115, [new Hit(guild.Leader.TacticusUserId, 100)]);

        Assert.Equal([114, 115], (await ReadAsync(guild.Leader.Client)).Seasons.Select(season => season.Season));
    }

    private async Task<(GuildRaidScenario Guild, Guid Former)> SeededAsync()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER, UpstreamRole.MEMBER, UpstreamRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        await guild.ConfirmAsync(guild.Members[1]);
        var former = Guid.NewGuid();
        var leader = guild.Leader.TacticusUserId;
        await guild.SeedSeasonAsync(113, [
            new Hit(leader, 100),
            new Hit(leader, 200),
            new Hit(leader, 5000, RemainingHp: 0),
            new Hit(leader, 700, DamageType: DamageType.Bomb),
            new Hit(former, 50),
            new Hit(former, 60),
        ], final: true, seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await guild.SeedSeasonAsync(114, [
            new Hit(leader, 100),
            new Hit(leader, 100),
            new Hit(guild.Members[1].TacticusUserId, 100),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        return (guild, former);
    }

    private static async Task<Guid> PlayerIdAsync(GuildRaidScenario guild, GuildRaidScenario.Account account) =>
        (await GuildTestHelpers.PlayerOfAsync(guild.Leader.Client, account.TacticusUserId)).PlayerId;

    private static void AssertSameGuildRow(GuildRaidTokensResponse expected, GuildRaidTokensResponse actual)
    {
        Assert.Equal(expected.Guild.Cells, actual.Guild.Cells);
        Assert.Equal(
            (expected.Guild.AverageTokens, expected.Guild.AverageBombs), (actual.Guild.AverageTokens, actual.Guild.AverageBombs));
    }

    private static GuildRaidTokensRow RowOf(GuildRaidTokensResponse tokens, Guid playerId) =>
        tokens.Players.Single(row => row.Player.PlayerId == playerId);

    private static async Task<GuildRaidTokensResponse> ReadAsync(HttpClient client)
    {
        var response = await client.GetAsync(Url, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidTokensResponse>(Ct))!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string issueCode)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"{issueCode}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
