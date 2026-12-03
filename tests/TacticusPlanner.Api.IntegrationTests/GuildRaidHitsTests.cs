using System.Net;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.TacticusApi.Models.Shared;
using Hit = TacticusPlanner.Api.IntegrationTests.GuildRaidScenario.Hit;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary><c>GET guild/raid/seasons/{season}/hits</c> by effective level (<c>guild-raid-performance</c>).</summary>
public sealed class GuildRaidHitsTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const int Season = 114;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WholeGuildReadsEveryHitInCompletionOrder()
    {
        var (guild, former) = await SeededAsync();
        var officer = guild.Members[0];

        var hits = await HitsAsync(officer.Client);

        Assert.Equal([300, 200, 100, 50], hits.Select(hit => hit.DamageDealt));
        Assert.Equal([false, false, false, true], hits.Select(hit => hit.Player.IsFormer));
        Assert.EndsWith(former.ToString()[^4..], hits[3].Player.Label);
        Assert.Equal(["titus", "calgar", "tigurius", "eliphas", "ragnar", "exitor"], hits[0].Units.Select(unit => unit.UnitId));
        Assert.True(hits[1].Player.IsCaller);
    }

    [Fact]
    public async Task OwnAndAggregatesReadsOnlyTheCallersHits()
    {
        var (guild, _) = await SeededAsync();
        var member = guild.Members[1];

        var hits = await HitsAsync(member.Client);

        Assert.Equal(100, Assert.Single(hits).DamageDealt);
        Assert.True(hits[0].Player.IsCaller);
    }

    [Fact]
    public async Task TheFilterDefaultsLikeTheSummaryAndAPickNarrowsIt()
    {
        var (guild, _) = await SeededAsync();
        var client = guild.Members[0].Client;
        await guild.SeedSeasonAsync(115, [
            new Hit(guild.Leader.TacticusUserId, 300),
            new Hit(guild.Leader.TacticusUserId, 5000, RemainingHp: 0),
            new Hit(guild.Leader.TacticusUserId, 80, Rarity.Mythic, UnitId: "guildBossAvatarMagnus:1", Set: 1),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);

        var defaults = (await client.GetFromJsonAsync<GuildRaidHitsResponse>(Path(115), Ct))!;
        var picked = (await client.GetFromJsonAsync<GuildRaidHitsResponse>(
            Path(115) + "?bosses=guildBossAvatarMagnus:Mythic", Ct))!;

        Assert.True(defaults.Filter.Automatic);
        Assert.Equal([300, 80], defaults.Hits.Select(hit => hit.DamageDealt));
        Assert.False(picked.Filter.Automatic);
        Assert.Equal(80, Assert.Single(picked.Hits).DamageDealt);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Path(115) + "?bosses=Magnus", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Path(115) + "?kills=7", Ct)).StatusCode);
    }

    [Fact]
    public async Task UnconfirmedAndUnknownSeasonsAreRefused()
    {
        var (guild, _) = await SeededAsync();

        await AssertProblemAsync(await guild.Members[2].Client.GetAsync(Path(Season), Ct),
            HttpStatusCode.Forbidden, "guildRaidAccessDenied");
        await AssertProblemAsync(await guild.Members[0].Client.GetAsync(Path(90), Ct),
            HttpStatusCode.NotFound, "guildRaidSeasonNotFound");
    }

    [Fact]
    public async Task NothingIdentifiesAPlayerBeyondTheirGuildPlayerId()
    {
        var (guild, former) = await SeededAsync();

        var response = await guild.Members[0].Client.GetAsync(Path(Season), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);

        foreach (var id in guild.Members.Select(member => member.TacticusUserId).Append(guild.Leader.TacticusUserId).Append(former))
        {
            Assert.DoesNotContain(id.ToString(), body, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("profileId", body, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A Leader, a confirmed Officer, a confirmed Member and a pending Member, with one hit each by the
    /// first three and one by a former member.</summary>
    private async Task<(GuildRaidScenario Guild, Guid Former)> SeededAsync()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER, UpstreamRole.MEMBER, UpstreamRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        await guild.ConfirmAsync(guild.Members[1]);
        var former = Guid.NewGuid();
        await guild.SeedSeasonAsync(Season, [
            new Hit(guild.Leader.TacticusUserId, 300, MachineOfWar: "exitor"),
            new Hit(guild.Members[0].TacticusUserId, 200),
            new Hit(guild.Members[1].TacticusUserId, 100),
            new Hit(former, 50),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        return (guild, former);
    }

    private static string Path(int season) => $"/api/v1/guild/raid/seasons/{season}/hits";

    private static async Task<IReadOnlyList<GuildRaidHit>> HitsAsync(HttpClient client)
    {
        var response = await client.GetAsync(Path(Season), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidHitsResponse>(Ct))!.Hits;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string issueCode)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"{issueCode}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
