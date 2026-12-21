using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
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

    private static DateTimeOffset Utc(int year, int month, int day) => new(year, month, day, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task WholeGuildGetsEveryRowAndTheSeasons()
    {
        var (guild, _) = await SeededAsync();

        var summary = await SummaryAsync(guild.Members[0].Client);

        // Dates come from the catalog's season calendar: season 112 starts 2026-10-21T10:00Z, every 14 days, 13 play days.
        Assert.Equal(
            [
                new GuildRaidSeasonRef(114, false, GuildRaidSeasonDetail.Full, Utc(2026, 11, 18), Utc(2026, 12, 1)),
                new GuildRaidSeasonRef(113, true, GuildRaidSeasonDetail.Full, Utc(2026, 11, 4), Utc(2026, 11, 17)),
                new GuildRaidSeasonRef(112, true, GuildRaidSeasonDetail.NotLoaded, Utc(2026, 10, 21), Utc(2026, 11, 3)),
            ],
            summary.Seasons.Take(3));
        // Without a recorded list, the 11 seasons below the newest can be loaded.
        Assert.Equal([.. Enumerable.Range(103, 10).Reverse()], summary.Seasons.Skip(2).Select(season => season.Season));
        GuildRaidBossPick[] automatic =
        [
            new("guildBossAvatarMortarion", GuildRaidDifficulty.Legendary),
            new("guildBossAvatarMortarion", GuildRaidDifficulty.Mythic),
        ];
        Assert.Equal(automatic, summary.Filter.Bosses);
        Assert.True(summary.Filter.Automatic);
        Assert.Equal(automatic, summary.AvailableBosses.Select(pair => new GuildRaidBossPick(pair.BossId, pair.Difficulty)));
        Assert.Equal((GuildRaidEncounterFilter.All, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude),
            (summary.Filter.Encounters, summary.Filter.Damage, summary.Filter.Kills));
        Assert.Equal(4, summary.Players!.Count);
        // Season-wide, ignoring the filter: the kill and the Mythic hit count, the bomb only as a bomb.
        Assert.Equal((5730L, 6, 1, 1),
            (summary.Totals!.BattleDamage, summary.Totals.BattleHits, summary.Totals.Bombs, summary.Totals.MainBossKills));
        Assert.Equal(2, summary.Enemies!.Count);
        Assert.All(Legendary(summary).TopHits!, hit => Assert.NotNull(hit.Player));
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
        Assert.All(enemy.TopHits!.Where(hit => hit.Damage != 100), hit => Assert.Null(hit.Player));
        // The former member's lineup was used by one player only.
        Assert.Null(enemy.TopHits!.Single(hit => hit.Damage == 50).Units);
        Assert.NotNull(summary.Totals);
        // Season-wide: the kill and the bomb count here even though the default filter leaves them out.
        var legendary = summary.Loops!.Single(loop => loop.Difficulty == GuildRaidDifficulty.Legendary);
        Assert.Equal(
            (5, GuildRaidLoopOutcome.Killed, GuildRaidLoopOutcome.Skipped, GuildRaidLoopOutcome.Skipped, 1, 4, (int?)0),
            (legendary.BossHits, legendary.BossOutcome, legendary.LeftPrimeOutcome, legendary.RightPrimeOutcome,
                legendary.Bombs, legendary.Members, legendary.BossRemainingHp));
        Assert.Equal(GuildRaidLoopOutcome.Alive, summary.Loops!.Single(loop => loop.Difficulty == GuildRaidDifficulty.Mythic).BossOutcome);
    }

    [Fact]
    public async Task UnconfirmedCallersGetTheGuildsFiguresWithoutRows()
    {
        var (guild, _) = await SeededAsync();

        var summary = await SummaryAsync(guild.Members[2].Client);

        Assert.Null(summary.Players);
        Assert.NotNull(summary.Enemies);
        Assert.All(Legendary(summary).TopHits!, hit => Assert.Null(hit.Player));
    }

    [Fact]
    public async Task OwnGetsNullGuildSectionsAndNoneIsRefused()
    {
        var (guild, _) = await SeededAsync();
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "Own", "None")).EnsureSuccessStatusCode();

        var own = await SummaryAsync(guild.Members[0].Client);
        Assert.Equal((null, null, null), (own.Totals, own.Loops, own.Comps));
        var average = Legendary(own);
        Assert.Equal(650.0 / 4, average.AverageDamage, 5);
        Assert.Equal(((int?)null, (int?)null, (int?)null, true),
            (average.Hits, average.Players, average.MaxDamage, average.TopHits is null));
        Assert.Equal(200.0 / (650.0 / 4), Assert.Single(own.Players!).Pi!.Value, 5);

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
            Path(Season) + "?bosses=guildBossAvatarMortarion:mythic&encounters=All&damage=All&kills=Include", Ct))!;
        Assert.Equal([new GuildRaidBossPick("guildBossAvatarMortarion", GuildRaidDifficulty.Mythic)], filtered.Filter.Bosses);
        Assert.False(filtered.Filter.Automatic);
        Assert.Equal(1, Assert.Single(filtered.Enemies!).Hits);

        foreach (var query in new[]
        {
            "encounters=Minions", "damage=Nuke", "kills=Some", "damage=5", "encounters=-1",
            "bosses=guildBossAvatarMortarion", "bosses=guildBossAvatarMortarion:Godly", "bosses=:Legendary",
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Path(Season)}?{query}", Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path(90), Ct)).StatusCode);
    }

    [Fact]
    public async Task WholeGuildExcludesPlayersFromBothReads()
    {
        var (guild, _) = await SeededAsync();
        var client = guild.Members[0].Client;
        var former = (await SummaryAsync(client)).Players!.Single(row => row.Player.IsFormer).Player.PlayerId;

        var summary = (await client.GetFromJsonAsync<GuildRaidSummaryResponse>($"{Path(Season)}?excludedPlayers={former}", Ct))!;
        Assert.Equal([former], summary.Filter.ExcludedPlayers);
        Assert.Equal(600.0 / 3, Legendary(summary).AverageDamage, 5);
        Assert.Equal(3, summary.Players!.Count);
        Assert.DoesNotContain(summary.Players, row => row.Player.PlayerId == former);
        // Season-wide sections still count the excluded player.
        Assert.Equal(6, summary.Totals!.BattleHits);

        var hits = (await client.GetFromJsonAsync<GuildRaidHitsResponse>(
            $"/api/v1/guild/raid/seasons/{Season}/hits?excludedPlayers={former}", Ct))!;
        Assert.Equal([former], hits.Filter.ExcludedPlayers);
        Assert.NotEmpty(hits.Hits);
        Assert.DoesNotContain(hits.Hits, hit => hit.Player.PlayerId == former);

        var unknown = (await client.GetFromJsonAsync<GuildRaidSummaryResponse>(
            $"{Path(Season)}?excludedPlayers={Guid.NewGuid()}", Ct))!;
        Assert.Equal(4, unknown.Players!.Count);
        Assert.Equal(650.0 / 4, Legendary(unknown).AverageDamage, 5);

        var repeated = (await client.GetFromJsonAsync<GuildRaidSummaryResponse>(
            $"{Path(Season)}?excludedPlayers={former},{former}&excludedPlayers={former}", Ct))!;
        Assert.Equal([former], repeated.Filter.ExcludedPlayers);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Path(Season)}?excludedPlayers=kraken", Ct)).StatusCode);
    }

    [Fact]
    public async Task OnlyWholeGuildMayExcludePlayers()
    {
        var (guild, _) = await SeededAsync();
        var member = guild.Members[1].Client;

        Assert.Empty((await SummaryAsync(member)).Filter.ExcludedPlayers);
        var hits = $"/api/v1/guild/raid/seasons/{Season}/hits";
        foreach (var path in new[] { Path(Season), hits })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await member.GetAsync($"{path}?excludedPlayers={Guid.NewGuid()}", Ct)).StatusCode);
            // A malformed id answers 400 on both reads, from any caller.
            Assert.Equal(HttpStatusCode.BadRequest, (await member.GetAsync($"{path}?excludedPlayers=kraken", Ct)).StatusCode);
        }

        // A caller the read does not allow gets its 403 with or without exclusions; a malformed id is still a 400.
        var unconfirmed = guild.Members[2].Client;
        var refused = await unconfirmed.GetAsync($"{hits}?excludedPlayers={Guid.NewGuid()}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("\"guildRaidAccessDenied\"", await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, (await unconfirmed.GetAsync($"{hits}?excludedPlayers=kraken", Ct)).StatusCode);
    }

    [Fact]
    public async Task OwnRowsCountTheirBombs()
    {
        var (guild, _) = await SeededAsync();
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "OwnAndAggregates", "OwnAndAggregates")).EnsureSuccessStatusCode();

        // The Officer's bomb is outside the default Battle filter but counts in their row.
        var officer = Assert.Single((await SummaryAsync(guild.Members[0].Client)).Players!);
        Assert.Equal((1, 1), (officer.Hits, officer.Bombs));
        Assert.Equal(0, Assert.Single((await SummaryAsync(guild.Members[1].Client)).Players!).Bombs);
    }

    [Fact]
    public async Task APickCountsTheBossAndItsPrimesAndNothingElse()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER);
        await guild.ConfirmAsync(guild.Members[0]);
        // The real catalog line-up for the scenario's season config: the Legendary tier, set 0, and the next set.
        var config = factory.Services.GetRequiredService<IGameCatalogProvider>().Current.RaidBossesView
            .Seasons["guild_boss_season_config_1"];
        var sets = config.Tiers.Single(tier => tier.Tier == (int)GuildRaidDifficulty.Legendary).Sets.OrderBy(set => set.Set).ToList();
        var boss = sets[0].Encounters.Single(encounter => encounter.EncounterType == "Boss");
        var prime = sets[0].Encounters.First(encounter => encounter.EncounterType != "Boss");
        var otherBoss = sets[1].Encounters.Single(encounter => encounter.EncounterType == "Boss");
        var leader = guild.Leader.TacticusUserId;
        await guild.SeedSeasonAsync(Season, [
            new Hit(leader, 300, UnitId: boss.UnitSetId),
            new Hit(leader, 100, UnitId: prime.UnitSetId, Encounter: TacticusApi.Models.GuildRaid.EncounterType.SideBoss,
                EncounterIndex: prime.EncounterIndex),
            new Hit(leader, 900, UnitId: otherBoss.UnitSetId, Set: sets[1].Set),
        ]);

        var picked = (await guild.Members[0].Client.GetFromJsonAsync<GuildRaidSummaryResponse>(
            Path(Season) + $"?bosses={boss.UnitSetId}:Legendary&encounters=All", Ct))!;

        Assert.Equal(
            new[] { boss.UnitSetId, prime.UnitSetId }.Order(StringComparer.Ordinal),
            picked.Enemies!.Select(enemy => enemy.UnitSetId).Order(StringComparer.Ordinal));
        Assert.Equal(400L, picked.Players!.Single().Damage);
        Assert.Equal(
            new[] { (boss.UnitSetId, sets[0].Set), (otherBoss.UnitSetId, sets[1].Set) }.OrderBy(pair => pair.UnitSetId, StringComparer.Ordinal)
                .Select(pair => new GuildRaidAvailableBoss(pair.UnitSetId, GuildRaidDifficulty.Legendary, pair.Set)),
            picked.AvailableBosses);
        var primeEntry = picked.Enemies!.Single(enemy => enemy.UnitSetId == prime.UnitSetId);
        Assert.Equal((boss.UnitSetId, sets[0].Set, prime.EncounterIndex), (primeEntry.BossId, primeEntry.Set, primeEntry.EncounterIndex));
        Assert.Equal(((int?)2, 200.0), (picked.Overall!.Hits, picked.Overall.AverageDamage));
    }

    [Fact]
    public async Task ASeasonWithoutHitsHasNoAutomaticPickAndNoAvailableBosses()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER);
        await guild.ConfirmAsync(guild.Members[0]);
        // The catalog knows this season's loop, but the guild has not hit anything yet.
        await guild.SeedSeasonAsync(Season, []);

        var summary = await SummaryAsync(guild.Members[0].Client);

        Assert.True(summary.Filter.Automatic);
        Assert.Empty(summary.Filter.Bosses);
        Assert.Empty(summary.AvailableBosses);
    }

    [Fact]
    public async Task LatestSkipsANewSeasonWithoutHits()
    {
        var (guild, _) = await SeededAsync();
        var client = guild.Members[0].Client;
        await guild.SeedSeasonAsync(115, []);

        var summary = (await client.GetFromJsonAsync<GuildRaidSummaryResponse>(Path("latest"), Ct))!;
        var hits = (await client.GetFromJsonAsync<GuildRaidHitsResponse>("/api/v1/guild/raid/seasons/latest/hits", Ct))!;

        Assert.Equal((114, 114), (summary.Season, hits.Season));
        Assert.Equal([115, 114, 113], summary.Seasons.Where(season => season.Detail != GuildRaidSeasonDetail.NotLoaded).Select(season => season.Season));
    }

    [Fact]
    public async Task LatestIsTheNewestStoredSeasonOnBothReads()
    {
        var (guild, _) = await SeededAsync();
        var client = guild.Members[0].Client;

        var summary = (await client.GetFromJsonAsync<GuildRaidSummaryResponse>(Path("latest"), Ct))!;
        var hits = (await client.GetFromJsonAsync<GuildRaidHitsResponse>("/api/v1/guild/raid/seasons/LATEST/hits", Ct))!;

        Assert.Equal((114, 114), (summary.Season, hits.Season));
        Assert.Equal([114, 113], summary.Seasons.Where(season => season.Detail != GuildRaidSeasonDetail.NotLoaded).Select(season => season.Season));
        foreach (var read in new[] { "summary", "hits" })
        {
            var response = await client.GetAsync($"/api/v1/guild/raid/seasons/newest/{read}", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task LatestWithNothingStoredIsNotFound()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER);
        await guild.ConfirmAsync(guild.Members[0]);

        var response = await guild.Members[0].Client.GetAsync(Path("latest"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("\"guildRaidSeasonNotFound\"", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task RaidStatusStillCarriesNoOtherMembersHits()
    {
        var (guild, _) = await SeededAsync();
        // A live observation with a hit of the leader's, so the read answers 200 with something to leak.
        factory.TacticusApi.ConfigureGuildRaidResponse(guild.Token, LiveRaid(guild.Leader.TacticusUserId));
        (await guild.Leader.Client.PostAsync("/api/v1/guild/raid-status/refresh", null, Ct)).EnsureSuccessStatusCode();

        var response = await guild.Members[0].Client.GetAsync("/api/v1/guild/raid-status", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain("\"hits\"", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(guild.Leader.TacticusUserId.ToString()[^4..], body, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Season 114 live, with one battle hit by <paramref name="attacker"/> on the first boss of the catalog
    /// configuration.</summary>
    private GuildRaidResponse LiveRaid(Guid attacker)
    {
        var catalog = factory.Services.GetRequiredService<IGameCatalogProvider>().Current;
        var tier = catalog.RaidBossesView.Seasons[GuildRaidScenario.CatalogConfig].Tiers[0];
        var set = tier.Sets[0];
        var boss = set.Encounters.First(encounter => encounter.EncounterType == "Boss");
        var maximumHp = catalog.RaidBossesView.Bosses
            .Single(unit => unit.UnitSetId == boss.UnitSetId)
            .StatProgression[boss.ProgressionIndex - 1].Health;
        return new GuildRaidResponse
        {
            Season = Season,
            SeasonConfigId = GuildRaidScenario.CatalogConfig,
            Entries =
            [
                new GuildRaidEntry
                {
                    UserId = attacker,
                    Tier = tier.Tier,
                    Set = set.Set,
                    EncounterIndex = boss.EncounterIndex,
                    RemainingHp = maximumHp / 2,
                    MaxHp = maximumHp,
                    EncounterType = EncounterType.Boss,
                    UnitId = $"{boss.UnitSetId}:{boss.ProgressionIndex}",
                    Rarity = Rarity.Common,
                    DamageDealt = maximumHp / 2,
                    DamageType = DamageType.Battle,
                    CompletedOn = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    GlobalConfigHash = "test-config",
                },
            ],
        };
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
        await guild.SeedSeasonAsync(113, [new Hit(guild.Leader.TacticusUserId, 10)], final: true, seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await guild.SeedSeasonAsync(Season, [
            new Hit(guild.Leader.TacticusUserId, 300, Heroes: Shared),
            new Hit(guild.Members[0].TacticusUserId, 200, Heroes: Shared),
            new Hit(guild.Members[1].TacticusUserId, 100, Heroes: Shared),
            new Hit(former, 50, Heroes: Rare),
            new Hit(guild.Leader.TacticusUserId, 5000, RemainingHp: 0, Heroes: Shared),
            new Hit(guild.Members[0].TacticusUserId, 700, DamageType: TacticusApi.Models.GuildRaid.DamageType.Bomb),
            new Hit(guild.Leader.TacticusUserId, 80, Rarity.Mythic, Set: 1),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        return (guild, former);
    }

    private static GuildRaidEnemySummary Legendary(GuildRaidSummaryResponse summary) =>
        summary.Enemies!.Single(enemy => enemy.Difficulty == GuildRaidDifficulty.Legendary);

    private static string Path(object season) => $"/api/v1/guild/raid/seasons/{season}/summary";

    private static async Task<GuildRaidSummaryResponse> SummaryAsync(HttpClient client)
    {
        var response = await client.GetAsync(Path(Season), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidSummaryResponse>(Ct))!;
    }
}
