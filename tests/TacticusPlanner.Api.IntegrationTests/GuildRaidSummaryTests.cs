using System.Net;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.TacticusApi.Models.Shared;
using Hit = TacticusPlanner.Api.IntegrationTests.GuildRaidScenario.Hit;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary><c>GET guild/raid/seasons/{season}/summary</c>: its filter and its sections by effective level
/// (<c>guild-raid-performance</c>).</summary>
public sealed class GuildRaidSummaryTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const int Season = 114;
    private static readonly string[] Shared = ["titus", "calgar", "tigurius", "eliphas", "ragnar"];
    private static readonly string[] Rare = ["abaddon", "haarken", "nicodemus", "jaeger", "sho"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WholeGuildGetsEveryRowAndTheSeasons()
    {
        var (guild, _) = await SeededAsync();

        var summary = await SummaryAsync(guild.Members[0].Client);

        Assert.Equal([new GuildRaidSeasonRef(114, false), new GuildRaidSeasonRef(113, true)], summary.Seasons);
        Assert.Equal([GuildRaidDifficulty.Legendary, GuildRaidDifficulty.Mythic], summary.Filter.Difficulties);
        Assert.Equal((GuildRaidEncounterFilter.Boss, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude),
            (summary.Filter.Encounters, summary.Filter.Damage, summary.Filter.Kills));
        Assert.Equal(4, summary.Players!.Count);
        // Season-wide, ignoring the filter: the kill and the Mythic hit count, the bomb only as a bomb.
        Assert.Equal((5730L, 6, 1, 1),
            (summary.Totals!.BattleDamage, summary.Totals.BattleHits, summary.Totals.Bombs, summary.Totals.MainBossKills));
        Assert.Equal(2, summary.Enemies!.Count);
        Assert.All(Legendary(summary).TopHits, hit => Assert.NotNull(hit.Player));
        Assert.Equal(3, Assert.Single(summary.Comps!).Players);
        Assert.NotEmpty(summary.Loops!);
    }

    [Fact]
    public async Task OwnAndAggregatesGetsTheGuildsFiguresAndOnlyItsOwnRow()
    {
        var (guild, _) = await SeededAsync();

        var summary = await SummaryAsync(guild.Members[1].Client);

        var row = Assert.Single(summary.Players!);
        Assert.True(row.Player.IsCaller);
        Assert.Equal(100.0 / (650.0 / 4), row.Pi!.Value, 5);
        var enemy = Legendary(summary);
        Assert.Equal(4, enemy.Players);
        Assert.All(enemy.TopHits.Where(hit => hit.Damage != 100), hit => Assert.Null(hit.Player));
        // The former member's lineup was used by one player only.
        Assert.Null(enemy.TopHits.Single(hit => hit.Damage == 50).Units);
        Assert.NotNull(summary.Totals);
    }

    [Fact]
    public async Task UnconfirmedCallersGetTheGuildsFiguresWithoutRows()
    {
        var (guild, _) = await SeededAsync();

        var summary = await SummaryAsync(guild.Members[2].Client);

        Assert.Null(summary.Players);
        Assert.NotNull(summary.Enemies);
        Assert.All(Legendary(summary).TopHits, hit => Assert.Null(hit.Player));
    }

    [Fact]
    public async Task OwnGetsNullGuildSectionsAndNoneIsRefused()
    {
        var (guild, _) = await SeededAsync();
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "Own", "None")).EnsureSuccessStatusCode();

        var own = await SummaryAsync(guild.Members[0].Client);
        Assert.Equal((null, null, null), (own.Enemies, own.Loops, own.Comps));
        Assert.Equal(200L, own.Totals!.BattleDamage);
        Assert.Single(own.Players!);

        var refused = await guild.Members[1].Client.GetAsync(Path(Season), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("\"guildRaidAccessDenied\"", await refused.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task FilterIsEchoedAndUnknownValuesAreRefused()
    {
        var (guild, _) = await SeededAsync();
        var client = guild.Members[0].Client;

        var filtered = (await client.GetFromJsonAsync<GuildRaidSummaryResponse>(
            Path(Season) + "?difficulties=mythic&encounters=All&damage=All&kills=Include", Ct))!;
        Assert.Equal([GuildRaidDifficulty.Mythic], filtered.Filter.Difficulties);
        Assert.Equal(1, Assert.Single(filtered.Enemies!).Hits);

        foreach (var query in new[] { "encounters=Minions", "difficulties=Godly", "damage=Nuke", "kills=Some" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Path(Season)}?{query}", Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path(90), Ct)).StatusCode);
    }

    [Fact]
    public async Task RaidStatusStillCarriesNoOtherMembersHits()
    {
        var (guild, _) = await SeededAsync();

        var body = await (await guild.Members[0].Client.GetAsync("/api/v1/guild/raid-status", Ct)).Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain("\"hits\"", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(guild.Leader.TacticusUserId.ToString()[^4..], body, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A Leader, a confirmed Officer, a confirmed Member and a pending Member. Season 114 holds four
    /// Legendary boss hits in the default filter (three with one shared lineup, averaging 162.5), a kill, a bomb, and a
    /// Mythic hit; season 113 is final.</summary>
    private async Task<(GuildRaidScenario Guild, Guid Former)> SeededAsync()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER, UpstreamRole.MEMBER, UpstreamRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        await guild.ConfirmAsync(guild.Members[1]);
        var former = Guid.NewGuid();
        await guild.SeedSeasonAsync(113, [new Hit(guild.Leader.TacticusUserId, 10)], final: true);
        await guild.SeedSeasonAsync(Season, [
            new Hit(guild.Leader.TacticusUserId, 300, Heroes: Shared),
            new Hit(guild.Members[0].TacticusUserId, 200, Heroes: Shared),
            new Hit(guild.Members[1].TacticusUserId, 100, Heroes: Shared),
            new Hit(former, 50, Heroes: Rare),
            new Hit(guild.Leader.TacticusUserId, 5000, RemainingHp: 0, Heroes: Shared),
            new Hit(guild.Members[0].TacticusUserId, 700, DamageType: TacticusApi.Models.GuildRaid.DamageType.Bomb),
            new Hit(guild.Leader.TacticusUserId, 80, Rarity.Mythic, Set: 1),
        ]);
        return (guild, former);
    }

    private static GuildRaidEnemySummary Legendary(GuildRaidSummaryResponse summary) =>
        summary.Enemies!.Single(enemy => enemy.Difficulty == GuildRaidDifficulty.Legendary);

    private static string Path(int season) => $"/api/v1/guild/raid/seasons/{season}/summary";

    private static async Task<GuildRaidSummaryResponse> SummaryAsync(HttpClient client)
    {
        var response = await client.GetAsync(Path(Season), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidSummaryResponse>(Ct))!;
    }
}
