using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using TacticusPlanner.TacticusApi.Models.Shared;
using Hit = TacticusPlanner.Api.IntegrationTests.GuildRaidScenario.Hit;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Which seasons keep their hits, and summarising the others (<c>guild-raid-season-history</c>).</summary>
public sealed class GuildRaidSeasonHistoryTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string RefreshPath = "/api/v1/guild/raid-status/refresh";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ANewSeasonSummarisesTheOldestOfTheThree()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(113, Hits(guild), final: true);
        await guild.SeedSeasonAsync(114, Hits(guild), final: true);

        await RefreshAsync(guild, live: 115);

        Assert.Equal(
            [(113, GuildRaidSeasonDetail.Summary, 0), (114, GuildRaidSeasonDetail.Full, 4), (115, GuildRaidSeasonDetail.Full, 1)],
            await SeasonsAsync(guild));
        await using var db = Db();
        var rows = await db.GuildRaidSeasonSummaryRows
            .Where(row => row.Season!.Guild!.Tag == guild.Tag && row.Season.SeasonNumber == 113)
            .ToListAsync(Ct);
        // 120 and 80 without a kill, 300 with one, and a bomb.
        Assert.Equal(
            [(GuildRaidDamageType.Bomb, false, 1, 50L, 50), (GuildRaidDamageType.Battle, false, 2, 200L, 120), (GuildRaidDamageType.Battle, true, 1, 300L, 300)],
            rows.OrderBy(row => row.DamageType).ThenBy(row => row.IsKill)
                .Select(row => (row.DamageType, row.IsKill, row.Hits, row.Damage, row.MaxDamage)));
        Assert.All(rows, row => Assert.Equal("guildBossAvatarMortarion", row.BossId));
    }

    [Fact]
    public async Task BetweenSeasonsTheTwoNewestKeepTheirHits()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(113, Hits(guild), final: true);
        await guild.SeedSeasonAsync(114, Hits(guild), final: true);

        await RefreshAsync(guild, live: null);
        await RefreshAsync(guild, live: null);

        Assert.All(await SeasonsAsync(guild), season => Assert.Equal((GuildRaidSeasonDetail.Full, 4), (season.Detail, season.Hits)));
    }

    [Fact]
    public async Task ExistingHistoryIsSummarisedOnePerRefreshOldestFirst()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        foreach (var season in Enumerable.Range(108, 8))
        {
            await guild.SeedSeasonAsync(season, Hits(guild), final: true);
        }

        await RefreshAsync(guild, live: null);
        Assert.Equal([108], await SummarisedAsync(guild));

        for (var refresh = 0; refresh < 6; refresh++)
        {
            await RefreshAsync(guild, live: null);
        }

        Assert.Equal([108, 109, 110, 111, 112, 113], await SummarisedAsync(guild));
    }

    [Fact]
    public async Task ASeasonWaitingForItsEndedReadKeepsItsHits()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(108, Hits(guild), final: false);
        await guild.SeedSeasonAsync(109, Hits(guild), final: true);
        await guild.SeedSeasonAsync(110, Hits(guild), final: false);

        await RefreshAsync(guild, live: 115);
        await RefreshAsync(guild, live: 115);
        await RefreshAsync(guild, live: 115);

        // 115 and 110 are the two newest. Of the older ones, 109 is final and summarised; 108 is not final, so it keeps
        // its hits however many refreshes pass, though it is older than 109.
        Assert.Equal(
            [
                (108, GuildRaidSeasonDetail.Full, 4), (109, GuildRaidSeasonDetail.Summary, 0),
                (110, GuildRaidSeasonDetail.Full, 4), (115, GuildRaidSeasonDetail.Full, 1),
            ],
            await SeasonsAsync(guild));
    }

    [Fact]
    public async Task AFailedSummaryKeepsTheHitsAndTheRefresh()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(112, Hits(guild), final: true);
        await guild.SeedSeasonAsync(113, Hits(guild), final: true);
        await guild.SeedSeasonAsync(114, Hits(guild), final: true);
        var seasonId = await SeasonIdAsync(guild, 112);
        var trigger = $"fail_summary_{seasonId.Value:N}";
        // Postgres refuses this season's summary rows, as a failing insert would. The names are a Guid, not input.
        var create = $"""
                CREATE FUNCTION {trigger}() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'refused'; END $$ LANGUAGE plpgsql;
                CREATE TRIGGER {trigger} BEFORE INSERT ON guild_raid_season_summaries FOR EACH ROW
                WHEN (NEW.guild_raid_season_id = '{seasonId.Value}') EXECUTE FUNCTION {trigger}();
                """;
        await using (var db = Db())
        {
            await db.Database.ExecuteSqlRawAsync(create, Ct);
        }

        try
        {
            var response = await RefreshResponseAsync(guild, live: null);

            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal((112, GuildRaidSeasonDetail.Full, 4), (await SeasonsAsync(guild))[0]);
            await using var db = Db();
            Assert.Equal(0, await db.GuildRaidSeasonSummaryRows.CountAsync(row => row.GuildRaidSeasonId == seasonId, Ct));
        }
        finally
        {
            await using var db = Db();
            var drop = $"DROP TRIGGER {trigger} ON guild_raid_season_summaries; DROP FUNCTION {trigger}();";
            await db.Database.ExecuteSqlRawAsync(drop, Ct);
        }
    }

    [Fact]
    public async Task TwoSummarisersOfOneGuildSummariseTheSeasonOnce()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(
            112, Enumerable.Range(0, 300).Select(index => new Hit(guild.Leader.TacticusUserId, 1_000 + index, Set: index % 5)), final: true);
        await guild.SeedSeasonAsync(113, Hits(guild), final: true);
        await guild.SeedSeasonAsync(114, Hits(guild), final: true);
        var guildId = await GuildIdAsync(guild);

        await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GuildRaidSeasonSummarizer>().RunIfDueAsync(guildId, Ct);
        }));

        await using var db = Db();
        var seasonId = await SeasonIdAsync(guild, 112);
        // One row per set: 300 battle hits by one player on five sets.
        Assert.Equal(5, await db.GuildRaidSeasonSummaryRows.CountAsync(row => row.GuildRaidSeasonId == seasonId, Ct));
        Assert.Equal(300, await db.GuildRaidSeasonSummaryRows.Where(row => row.GuildRaidSeasonId == seasonId).SumAsync(row => row.Hits, Ct));
        Assert.Equal((112, GuildRaidSeasonDetail.Summary, 0), (await SeasonsAsync(guild))[0]);
    }

    [Fact]
    public async Task EveryRosterSaveRecordsTheServedSeasons()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, [112, 113, 114, 115]);
        Assert.Equal("112,113,114,115", await ServedAsync(guild));

        factory.TacticusApi.ConfigureGuildRaidSeasons(guild.Token, 116, 113, 114, 115);
        await guild.SyncAsync();
        Assert.Equal("113,114,115,116", await ServedAsync(guild));

        factory.TacticusApi.ConfigureGuildRaidSeasons(guild.Token, 114, 115, 116, 117);
        await MakeRosterRefreshDueAsync(guild);
        await RefreshAsync(guild, live: null);
        Assert.Equal("114,115,116,117", await ServedAsync(guild));
    }

    [Fact]
    public async Task AFailedRosterRefreshKeepsTheList()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, [112, 113, 114, 115]);
        factory.TacticusApi.ConfigureGuildUnavailable(guild.Token);

        await MakeRosterRefreshDueAsync(guild);
        await RefreshAsync(guild, live: null);

        Assert.Equal("112,113,114,115", await ServedAsync(guild));
    }

    /// <summary>The recorded seasons, comma-joined; null when none is recorded.</summary>
    private async Task<string?> ServedAsync(GuildRaidScenario guild)
    {
        await using var db = Db();
        var served = await db.Guilds.Where(entity => entity.Tag == guild.Tag).Select(entity => entity.RaidSeasonsServed).SingleAsync(Ct);
        return served is null ? null : string.Join(',', served);
    }

    private async Task MakeRosterRefreshDueAsync(GuildRaidScenario guild)
    {
        await using var db = Db();
        var dayOld = DateTimeOffset.UtcNow - GuildRosterRefreshService.MaxAge - TimeSpan.FromHours(1);
        await db.Guilds.Where(entity => entity.Tag == guild.Tag).ExecuteUpdateAsync(set => set
            .SetProperty(entity => entity.LastSyncSucceededAt, dayOld)
            .SetProperty(entity => entity.LastSyncAttemptedAt, dayOld), Ct);
    }

    [Fact]
    public async Task SeasonsAreListedByDetailAndALoadableOneHasNoSummary()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, [111, 112, 113, 114, 115]);
        foreach (var season in new[] { 112, 113, 114 })
        {
            await guild.SeedSeasonAsync(season, Hits(guild), final: true);
        }

        await guild.SeedSeasonAsync(115, Hits(guild));
        await SummariseAsync(guild, times: 2);

        var summary = await SummaryAsync(guild.Leader.Client, 115);

        Assert.Equal(
            [
                (115, false, GuildRaidSeasonDetail.Full),
                (114, true, GuildRaidSeasonDetail.Full),
                (113, true, GuildRaidSeasonDetail.Summary),
                (112, true, GuildRaidSeasonDetail.Summary),
                .. Enumerable.Range(104, 8).Reverse().Select(season => (season, true, GuildRaidSeasonDetail.NotLoaded)),
            ],
            summary.Seasons.Select(season => (season.Season, season.Final, season.Detail)));
        Assert.All(summary.Seasons, season => Assert.NotNull(season.StartsAt));
        var loadable = await guild.Leader.Client.GetAsync(SummaryPath(111), Ct);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, loadable.StatusCode);
        Assert.Contains(GuildRaidReadAccess.SeasonNotFoundIssueCode, await loadable.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASummarisedSeasonReadsTheFiguresItsHitsGave(bool own)
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, TacticusApi.Models.Guild.GuildRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        if (own)
        {
            (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "Own", "Own")).EnsureSuccessStatusCode();
        }

        var member = guild.Members[0].TacticusUserId;
        await guild.SeedSeasonAsync(113, [
            .. Hits(guild),
            new Hit(member, 90),
            new Hit(member, 400, RemainingHp: 0),
            new Hit(member, 70, Rarity.Mythic, Set: 1),
            new Hit(member, 60, Encounter: EncounterType.SideBoss, EncounterIndex: 1, UnitId: "guildPrimeTyphus"),
            new Hit(guild.Leader.TacticusUserId, 30, Encounter: EncounterType.SideBoss, EncounterIndex: 1, UnitId: "guildPrimeTyphus"),
        ], final: true, seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await guild.SeedSeasonAsync(114, Hits(guild), final: true);
        await guild.SeedSeasonAsync(115, Hits(guild));
        var client = guild.Members[0].Client;
        var queries = new[] { string.Empty, "?kills=Include&damage=All", "?encounters=Primes", "?encounters=Boss&damage=Bomb" };
        var before = new List<GuildRaidSummaryResponse>();
        foreach (var query in queries)
        {
            before.Add(await SummaryAsync(client, 113, query));
        }

        await SummariseAsync(guild, times: 1);

        foreach (var (query, expected) in queries.Zip(before))
        {
            var actual = await SummaryAsync(client, 113, query);
            Assert.Equal(Figures(expected), Figures(actual));
            Assert.Equal(expected.Filter.Bosses, actual.Filter.Bosses);
            Assert.Equal(
                (expected.Filter.Encounters, expected.Filter.Damage, expected.Filter.Kills),
                (actual.Filter.Encounters, actual.Filter.Damage, actual.Filter.Kills));
            Assert.Equal(expected.AvailableBosses, actual.AvailableBosses);
            // Loops and comps are kept as the hits gave them; each top hit keeps its team.
            Assert.Equal(JsonSerializer.Serialize(expected.Loops), JsonSerializer.Serialize(actual.Loops));
            Assert.Equal(JsonSerializer.Serialize(expected.Comps), JsonSerializer.Serialize(actual.Comps));
            Assert.Equal(
                JsonSerializer.Serialize(TopHits(expected).FirstOrDefault()?.Units),
                JsonSerializer.Serialize(TopHits(actual).FirstOrDefault()?.Units));
        }
    }

    [Fact]
    public async Task KillsExcludedLeaveTheKillRowOut()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(113, Hits(guild), final: true);
        await guild.SeedSeasonAsync(114, Hits(guild), final: true);
        await guild.SeedSeasonAsync(115, Hits(guild));
        await SummariseAsync(guild, times: 1);

        var leader = Assert.Single((await SummaryAsync(guild.Leader.Client, 113)).Players!);

        Assert.Equal((2, 200L, 120), (leader.Hits, leader.Damage, leader.MaxDamage));
        Assert.Equal(1, leader.Bombs);
    }

    [Fact]
    public async Task TopHitsOfASummarisedSeasonAreEachPlayersBestWithTheirTeam()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, TacticusApi.Models.Guild.GuildRole.MEMBER);
        var a = guild.Leader.TacticusUserId;
        var b = guild.Members[0].TacticusUserId;
        await guild.SeedSeasonAsync(113, [
            new Hit(a, 900, Rarity.Mythic), new Hit(a, 850, Rarity.Mythic), new Hit(b, 700, Rarity.Mythic), new Hit(b, 600, Rarity.Mythic),
        ], final: true);
        await guild.SeedSeasonAsync(114, Hits(guild), final: true);
        await guild.SeedSeasonAsync(115, Hits(guild));
        await SummariseAsync(guild, times: 1);

        var enemy = Assert.Single((await SummaryAsync(guild.Leader.Client, 113)).Enemies!);

        // The Leader (A) reads it.
        Assert.Equal([(900, true), (700, false)], enemy.TopHits!.Select(hit => (hit.Damage, hit.Player!.IsCaller)));
        Assert.All(enemy.TopHits!, hit => Assert.NotEmpty(hit.Units!));
    }

    [Fact]
    public async Task ASummarisedSeasonHasNoHitList()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await guild.SeedSeasonAsync(112, Hits(guild), final: true);
        await guild.SeedSeasonAsync(113, Hits(guild), final: true);
        await guild.SeedSeasonAsync(114, Hits(guild));
        await SummariseAsync(guild, times: 1);

        var response = await guild.Leader.Client.GetAsync("/api/v1/guild/raid/seasons/112/hits", Ct);

        Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(GuildRaidReadAccess.SeasonSummarizedIssueCode, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(System.Net.HttpStatusCode.OK, (await guild.Leader.Client.GetAsync("/api/v1/guild/raid/seasons/113/hits", Ct)).StatusCode);
    }

    [Fact]
    public async Task OpeningAnOlderSeasonStoresItsSummaryAndChangesNothingElse()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, [.. Enumerable.Range(108, 8)], TacticusApi.Models.Guild.GuildRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        await RefreshAsync(guild, live: 115);
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, PastSeason(110, Entry(guild, 500), Entry(guild, 300), Entry(guild, 700, kill: true)));
        var before = await SnapshotAsync(guild);

        var response = await LoadAsync(guild.Members[0].Client, 110);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var loaded = (await response.Content.ReadFromJsonAsync<GuildRaidSeasonRef>(Ct))!;
        Assert.Equal((110, true, GuildRaidSeasonDetail.Summary), (loaded.Season, loaded.Final, loaded.Detail));
        Assert.NotNull(loaded.StartsAt);
        Assert.Equal([110], factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
        await using (var db = Db())
        {
            var season = await db.GuildRaidSeasons.AsNoTracking()
                .SingleAsync(entity => entity.Guild!.Tag == guild.Tag && entity.SeasonNumber == 110, Ct);
            Assert.Equal((GuildRaidSeasonDetail.Summary, GuildRaidSeasonSource.Loaded), (season.Detail, season.Source));
            Assert.NotNull(season.FinalizedAt);
            Assert.Equal(0, await db.GuildRaidAttacks.CountAsync(attack => attack.GuildRaidSeasonId == season.Id, Ct));
            Assert.Equal(3, await db.GuildRaidSeasonSummaryRows.Where(row => row.GuildRaidSeasonId == season.Id).SumAsync(row => row.Hits, Ct));
        }

        // Loading stores one season and changes nothing else: no stored season, live observation, ended season or cooldown.
        Assert.Equal(before, await SnapshotAsync(guild));
        var summary = await SummaryAsync(guild.Leader.Client, 110, "?kills=Include");
        Assert.Equal((3, 1500L), (summary.Totals!.BattleHits, summary.Totals.BattleDamage));
        // Its loops are kept from the hits read, and its top hit keeps its team.
        var loop = Assert.Single(summary.Loops!);
        Assert.Equal((3, GuildRaidLoopOutcome.Killed), (loop.BossHits, loop.BossOutcome));
        Assert.NotEmpty(summary.Enemies![0].TopHits![0].Units!);
        Assert.Contains(summary.Seasons, season => (season.Season, season.Detail) == (110, GuildRaidSeasonDetail.Summary));

        var again = await LoadAsync(guild.Leader.Client, 110);
        Assert.Equal(GuildRaidSeasonDetail.Summary, (await again.Content.ReadFromJsonAsync<GuildRaidSeasonRef>(Ct))!.Detail);
        Assert.Equal([110], factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
    }

    [Fact]
    public async Task TwoMembersLoadingOneSeasonMakeOneUpstreamCall()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, TacticusApi.Models.Guild.GuildRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        await RefreshAsync(guild, live: 115);
        var release = new TaskCompletionSource<GuildRaidResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, 109, () => release.Task);

        var first = LoadAsync(guild.Leader.Client, 109);
        var second = LoadAsync(guild.Members[0].Client, 109);
        while (factory.TacticusApi.GuildRaidSeasonCalls(guild.Token).Count == 0)
        {
            await Task.Delay(10, Ct);
        }

        await Task.Delay(100, Ct);
        release.SetResult(PastSeason(109, Entry(guild, 500)));

        Assert.All(await Task.WhenAll(first, second), response => Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode));
        Assert.Equal([109], factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
    }

    [Fact]
    public async Task ASeasonTacticusNoLongerServesSetsTheFloorOnItsThirdMiss()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await RefreshAsync(guild, live: 115);
        factory.TacticusApi.ConfigureGuildRaidSeasonRejection(guild.Token, 104, System.Net.HttpStatusCode.NotFound);

        for (var miss = 1; miss <= 3; miss++)
        {
            Assert.Contains(104, await NotLoadedAsync(guild));
            var response = await LoadAsync(guild.Leader.Client, 104);
            Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
            Assert.Contains(GuildRaidReadAccess.SeasonNotFoundIssueCode, await response.Content.ReadAsStringAsync(Ct));
        }

        Assert.DoesNotContain(104, await NotLoadedAsync(guild));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await LoadAsync(guild.Leader.Client, 104)).StatusCode);
        Assert.Equal([104, 104, 104], factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
        Assert.Equal([115], (await SeasonsAsync(guild)).Select(season => season.Season));
    }

    [Fact]
    public async Task HistoryLoadsSetTheFloorWhenSeveralSeasonsInARowAreGone()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await RefreshAsync(guild, live: 115);
        foreach (var season in Enumerable.Range(107, 8))
        {
            factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, PastSeason(season, Entry(guild, 500)));
        }

        foreach (var season in Enumerable.Range(104, 3))
        {
            factory.TacticusApi.ConfigureGuildRaidSeasonRejection(guild.Token, season, System.Net.HttpStatusCode.NotFound);
        }

        Assert.Equal([106, 105, 104], (await LoadHistoryAsync(guild.Leader.Client)).NotFound);
        Assert.Equal([106, 105, 104], await NotLoadedAsync(guild));
        Assert.Equal([106, 105, 104], (await LoadHistoryAsync(guild.Leader.Client)).NotFound);
        Assert.Equal([106, 105, 104], await NotLoadedAsync(guild));

        // The third load's 404 for 106 sets the floor, so it stops there: 105 and 104 are not asked again.
        Assert.Equal([106], (await LoadHistoryAsync(guild.Leader.Client)).NotFound);

        // Each load counted 106, the newest missing season, so nothing at or below it is listed or asked for again.
        Assert.Empty(await NotLoadedAsync(guild));
        var calls = factory.TacticusApi.GuildRaidSeasonCalls(guild.Token).Count;
        Assert.Empty((await LoadHistoryAsync(guild.Leader.Client)).NotFound);
        Assert.Equal(calls, factory.TacticusApi.GuildRaidSeasonCalls(guild.Token).Count);
    }

    [Fact]
    public async Task CallersJoiningOneReadCountItsMissOnceAndWaitForIt()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await RefreshAsync(guild, live: 115);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, 105, async () =>
        {
            await release.Task;
            throw await FakeTacticusApi.CreateGuildApiExceptionAsync(System.Net.HttpStatusCode.NotFound);
        });
        GuildId guildId;
        string token;
        await using (var db = Db())
        {
            var stored = await db.Guilds.AsNoTracking().SingleAsync(entity => entity.Tag == guild.Tag, Ct);
            (guildId, token) = (stored.Id, stored.GuildApiToken!);
        }

        // Holding the sync state's row lock keeps the count from being stored until the lock is let go.
        await using var lockDb = Db();
        await using var rowLock = await lockDb.Database.BeginTransactionAsync(Ct);
        await lockDb.Database.ExecuteSqlInterpolatedAsync(
            $"select 1 from guild_raid_sync_states where guild_id = {guildId.Value} for update", Ct);

        // Each call joins the shared read before it first awaits, and the read is held, so all three share it: a
        // history load's later read that doesn't count, and two that do.
        var coordinator = factory.Services.GetRequiredService<GuildRaidSeasonLoadCoordinator>();
        var uncounted = coordinator.LoadAsync(guildId, token, 105, Ct, countMiss: false);
        var counted = new[] { coordinator.LoadAsync(guildId, token, 105, Ct), coordinator.LoadAsync(guildId, token, 105, Ct) };
        release.SetResult();

        // The read has answered once the uncounted caller returns; neither counting caller returns before its count
        // is stored.
        Assert.IsType<GuildRaidSeasonLoadResult.NotFound>(await uncounted);
        await Task.Delay(500, Ct);
        Assert.All(counted, task => Assert.False(task.IsCompleted));
        await rowLock.RollbackAsync(Ct);

        Assert.All(await Task.WhenAll([uncounted, .. counted]), result => Assert.IsType<GuildRaidSeasonLoadResult.NotFound>(result));
        Assert.Single(factory.TacticusApi.GuildRaidSeasonCalls(guild.Token), season => season == 105);
        Assert.Equal((105, 1), await MissAsync(guild));
    }

    private async Task<(int?, int)> MissAsync(GuildRaidScenario guild)
    {
        await using var db = Db();
        var state = await db.GuildRaidSyncStates.AsNoTracking().SingleAsync(entity => entity.Guild!.Tag == guild.Tag, Ct);
        return (state.HistoryMissSeason, state.HistoryMissCount);
    }

    [Fact]
    public async Task AnEmptyAnswerSetsTheFloorAtOnce()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await RefreshAsync(guild, live: 115);
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, PastSeason(107));

        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await LoadAsync(guild.Leader.Client, 107)).StatusCode);

        Assert.Equal([114, 113, 112, 111, 110, 109, 108], await NotLoadedAsync(guild));
        Assert.Equal([115], (await SeasonsAsync(guild)).Select(season => season.Season));
    }

    [Fact]
    public async Task UnreadableAndUnavailableAnswersStoreNothing()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await RefreshAsync(guild, live: 115);
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, 106, () => Task.FromResult(PastSeason(105, Entry(guild, 500))));
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, 105, () => throw new HttpRequestException("Simulated outage."));

        var otherSeason = await LoadAsync(guild.Leader.Client, 106);
        Assert.Equal(System.Net.HttpStatusCode.BadGateway, otherSeason.StatusCode);
        Assert.Contains(LoadGuildRaidSeasonEndpoint.TacticusUnavailableIssueCode, await otherSeason.Content.ReadAsStringAsync(Ct));
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, (await LoadAsync(guild.Leader.Client, 105)).StatusCode);

        Assert.Equal([115], (await SeasonsAsync(guild)).Select(season => season.Season));
        Assert.Contains(105, await NotLoadedAsync(guild));
    }

    [Fact]
    public async Task NoneAccessAndANonListedSeasonAreRefusedWithoutAnUpstreamCall()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, TacticusApi.Models.Guild.GuildRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        await RefreshAsync(guild, live: 115);
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "WholeGuild", "None")).EnsureSuccessStatusCode();

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await LoadAsync(guild.Members[0].Client, 110)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await LoadAsync(guild.Leader.Client, 90)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await LoadAsync(guild.Leader.Client, 116)).StatusCode);
        Assert.Empty(factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
    }

    [Fact]
    public async Task LoadingTheHistoryStoresTheMissingSeasonsNewestFirstAndSkipsMissingOnes()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await RefreshAsync(guild, live: 115);
        foreach (var season in Enumerable.Range(104, 11).Where(season => season != 113))
        {
            factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, PastSeason(season, Entry(guild, 500)));
        }

        factory.TacticusApi.ConfigureGuildRaidSeasonRejection(guild.Token, 113, System.Net.HttpStatusCode.NotFound);

        var history = await LoadHistoryAsync(guild.Leader.Client);

        Assert.Equal([114, 112, 111, 110, 109, 108, 107, 106, 105, 104], history.Loaded);
        Assert.Equal([113], history.NotFound);
        Assert.Null(history.FailedAt);
        Assert.Null(history.FailureIssueCode);
        Assert.Equal([.. Enumerable.Range(104, 11).Reverse()], factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
        Assert.Equal(
            [(115, GuildRaidSeasonDetail.Full), .. history.Loaded.Select(season => (season, GuildRaidSeasonDetail.Summary))],
            (await SeasonsAsync(guild)).Select(season => (season.Season, season.Detail)).OrderByDescending(season => season.Season));
    }

    [Fact]
    public async Task LoadingTheHistoryStopsAtTwelveStoredSeasons()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, [100, 115]);
        await RefreshAsync(guild, live: 115);
        foreach (var season in Enumerable.Range(104, 11).Append(100))
        {
            factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, PastSeason(season, Entry(guild, 500)));
        }

        var history = await LoadHistoryAsync(guild.Leader.Client);

        Assert.Equal([.. Enumerable.Range(104, 11).Reverse()], history.Loaded);
        Assert.DoesNotContain(100, factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
        Assert.Equal(GuildRaidSeasonHistory.Kept, (await SeasonsAsync(guild)).Count);

        var again = await LoadHistoryAsync(guild.Leader.Client);
        Assert.Empty(again.Loaded);
        Assert.Equal(11, factory.TacticusApi.GuildRaidSeasonCalls(guild.Token).Count);
    }

    [Fact]
    public async Task AFailedReadStopsTheHistoryAndKeepsWhatLoaded()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        await RefreshAsync(guild, live: 115);
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, PastSeason(114, Entry(guild, 500)));
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, PastSeason(113, Entry(guild, 500)));
        factory.TacticusApi.ConfigureGuildRaidSeason(guild.Token, 112, () => throw new HttpRequestException("Simulated outage."));

        var history = await LoadHistoryAsync(guild.Leader.Client);

        Assert.Equal([114, 113], history.Loaded);
        Assert.Equal((112, LoadGuildRaidHistoryEndpoint.TacticusUnreachableIssueCode), (history.FailedAt, history.FailureIssueCode));
        Assert.Equal([114, 113, 112], factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
        Assert.Equal([113, 114, 115], (await SeasonsAsync(guild)).Select(season => season.Season));
    }

    [Fact]
    public async Task LoadingTheHistoryWithNothingToLoadOrNoAccessMakesNoUpstreamCall()
    {
        var unstored = await GuildRaidScenario.CreateAsync(factory);
        var empty = await LoadHistoryAsync(unstored.Leader.Client);
        Assert.Equal((0, 0, (int?)null), (empty.Loaded.Count, empty.NotFound.Count, empty.FailedAt));
        Assert.Empty(factory.TacticusApi.GuildRaidSeasonCalls(unstored.Token));

        var guild = await GuildRaidScenario.CreateAsync(factory, TacticusApi.Models.Guild.GuildRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        await RefreshAsync(guild, live: 115);
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "WholeGuild", "None")).EnsureSuccessStatusCode();

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await LoadHistoryResponseAsync(guild.Members[0].Client)).StatusCode);
        Assert.Empty(factory.TacticusApi.GuildRaidSeasonCalls(guild.Token));
    }

    private static Task<HttpResponseMessage> LoadHistoryResponseAsync(HttpClient client) =>
        client.PostAsync("/api/v1/guild/raid/seasons/load-history", null, Ct);

    private static async Task<GuildRaidHistoryLoadResponse> LoadHistoryAsync(HttpClient client)
    {
        var response = await LoadHistoryResponseAsync(client);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<GuildRaidHistoryLoadResponse>(Ct))!;
    }

    private static Task<HttpResponseMessage> LoadAsync(HttpClient client, int season) =>
        client.PostAsync($"/api/v1/guild/raid/seasons/{season}/load", null, Ct);

    private static async Task<List<int>> NotLoadedAsync(GuildRaidScenario guild) =>
        [.. (await SummaryAsync(guild.Leader.Client, 115)).Seasons
            .Where(season => season.Detail == GuildRaidSeasonDetail.NotLoaded).Select(season => season.Season)];

    /// <summary>The sync state but its history fields, and every stored season's observation, as one string.</summary>
    private async Task<string> SnapshotAsync(GuildRaidScenario guild)
    {
        await using var db = Db();
        var state = await db.GuildRaidSyncStates.AsNoTracking().SingleAsync(entity => entity.Guild!.Tag == guild.Tag, Ct);
        var seasons = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.Guild!.Tag == guild.Tag && season.Source == GuildRaidSeasonSource.Observed)
            .OrderBy(season => season.SeasonNumber)
            .Select(season => $"{season.SeasonNumber} {season.Detail} {season.ObservedAt:O} {season.FinalizedAt:O} {season.UpdatedAt:O} {season.Attacks.Count}")
            .ToListAsync(Ct);
        return string.Join('\n', [
            $"{state.State} {state.ObservedAt:O} {state.LastAttemptedAt:O} {state.ActiveSeasonId} {state.EndedSeasonNumber} {state.EndedSeasonAttemptedAt:O} {state.EndedSeasonNotFoundCount}",
            .. seasons]);
    }

    private static GuildRaidResponse PastSeason(int number, params GuildRaidEntry[] entries) => new()
    {
        Season = number,
        SeasonConfigId = GuildRaidScenario.CatalogConfig,
        Entries = [.. entries],
    };

    private static GuildRaidEntry Entry(GuildRaidScenario guild, int damage, bool kill = false) => new()
    {
        UserId = guild.Leader.TacticusUserId,
        Tier = 3,
        EncounterType = EncounterType.Boss,
        UnitId = "guildBossAvatarMortarion:3",
        Rarity = Rarity.Legendary,
        RemainingHp = kill ? 0 : 500,
        MaxHp = 1_000_000,
        DamageDealt = damage,
        DamageType = DamageType.Battle,
        StartedOn = 1_780_000_000,
        CompletedOn = 1_780_000_100 + damage,
        HeroDetails = [new GuildRaidUnit { UnitId = "ultraTigurius", Power = 5700 }],
        GlobalConfigHash = "config",
    };

    private static string SummaryPath(int season, string query = "") => $"/api/v1/guild/raid/seasons/{season}/summary{query}";

    private static async Task<GuildRaidSummaryResponse> SummaryAsync(HttpClient client, int season, string query = "") =>
        (await client.GetFromJsonAsync<GuildRaidSummaryResponse>(SummaryPath(season, query), Ct))!;

    private async Task SummariseAsync(GuildRaidScenario guild, int times)
    {
        var guildId = await GuildIdAsync(guild);
        for (var run = 0; run < times; run++)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GuildRaidSeasonSummarizer>().RunIfDueAsync(guildId, Ct);
        }
    }

    private static IEnumerable<GuildRaidTopHit> TopHits(GuildRaidSummaryResponse summary) =>
        (summary.Overall?.TopHits ?? []).Concat((summary.Enemies ?? []).SelectMany(enemy => enemy.TopHits ?? []));

    /// <summary>Every figure a summary keeps, with each average and PI to 9 decimals; top hits, loops and comps left out.</summary>
    private static string Figures(GuildRaidSummaryResponse summary)
    {
        static string N(double? value) => value is { } number ? Math.Round(number, 9).ToString("R", System.Globalization.CultureInfo.InvariantCulture) : "-";
        var lines = new List<string>
        {
            $"totals {summary.Totals}",
            $"overall {summary.Overall?.Hits} {summary.Overall?.Players} {N(summary.Overall?.AverageDamage)} {summary.Overall?.MaxDamage}",
        };
        lines.AddRange((summary.Enemies ?? []).Select(enemy =>
            $"enemy {enemy.UnitSetId} {enemy.Difficulty} {enemy.EncounterType} {enemy.BossId} {enemy.Set} {enemy.EncounterIndex} {enemy.Hits} {enemy.Players} {N(enemy.AverageDamage)} {enemy.MaxDamage}"));
        lines.AddRange((summary.Players ?? []).SelectMany(player => new[]
            {
                $"player {player.Player.PlayerId} {player.Hits} {player.Bombs} {player.Damage} {N(player.AverageDamage)} {player.MaxDamage} {N(player.Pi)}",
            }
            .Concat(player.Enemies.Select(enemy =>
                $"  {enemy.UnitSetId} {enemy.Difficulty} {enemy.Set} {enemy.EncounterIndex} {enemy.Hits} {N(enemy.AverageDamage)} {enemy.MaxDamage} {N(enemy.Pi)}"))));
        return string.Join('\n', lines);
    }

    /// <summary>The Leader's 120 and 80 on Legendary Mortarion, a 300 that killed it, and a bomb of 50.</summary>
    private static Hit[] Hits(GuildRaidScenario guild) =>
    [
        new(guild.Leader.TacticusUserId, 120),
        new(guild.Leader.TacticusUserId, 80),
        new(guild.Leader.TacticusUserId, 300, RemainingHp: 0),
        new(guild.Leader.TacticusUserId, 50, DamageType: DamageType.Bomb),
    ];

    private async Task RefreshAsync(GuildRaidScenario guild, int? live) =>
        (await RefreshResponseAsync(guild, live)).EnsureSuccessStatusCode();

    /// <param name="live">The live season, one hit in; none when null.</param>
    private async Task<HttpResponseMessage> RefreshResponseAsync(GuildRaidScenario guild, int? live)
    {
        factory.TacticusApi.ConfigureGuildRaidResponse(
            guild.Token, live is { } number ? LiveSeason(guild, number) : new GuildRaidResponse());
        await using (var db = Db())
        {
            var expired = DateTimeOffset.UtcNow - GuildRaidStatusService.CooldownWindow - TimeSpan.FromSeconds(1);
            await db.GuildRaidSyncStates.Where(state => state.Guild!.Tag == guild.Tag)
                .ExecuteUpdateAsync(set => set.SetProperty(state => state.LastAttemptedAt, expired), Ct);
        }

        return await guild.Leader.Client.PostAsync(RefreshPath, null, Ct);
    }

    /// <summary>A live season with one Leader hit on the first boss of the first catalogued config.</summary>
    private GuildRaidResponse LiveSeason(GuildRaidScenario guild, int number)
    {
        var config = factory.Services.GetRequiredService<IGameCatalogProvider>().Current.RaidBossesView.Seasons
            .OrderBy(pair => pair.Key, StringComparer.Ordinal).First();
        var tier = config.Value.Tiers[0];
        var boss = tier.Sets[0].Encounters.First(encounter => encounter.EncounterType == "Boss");
        return new GuildRaidResponse
        {
            Season = number,
            SeasonConfigId = config.Key,
            Entries =
            [
                new GuildRaidEntry
                {
                    UserId = guild.Leader.TacticusUserId,
                    Tier = tier.Tier,
                    Rarity = (Rarity)tier.Tier,
                    Set = tier.Sets[0].Set,
                    EncounterIndex = boss.EncounterIndex,
                    EncounterType = EncounterType.Boss,
                    UnitId = boss.UnitSetId,
                    RemainingHp = 500,
                    MaxHp = 1000,
                    DamageDealt = 500,
                    DamageType = DamageType.Battle,
                    StartedOn = 1_780_000_000,
                    CompletedOn = 1_780_000_100,
                    HeroDetails = [new GuildRaidUnit { UnitId = "ultraTigurius", Power = 5700 }],
                    GlobalConfigHash = "config",
                },
            ],
        };
    }

    private async Task<List<(int Season, GuildRaidSeasonDetail Detail, int Hits)>> SeasonsAsync(GuildRaidScenario guild)
    {
        await using var db = Db();
        var seasons = await db.GuildRaidSeasons.Where(season => season.Guild!.Tag == guild.Tag)
            .OrderBy(season => season.SeasonNumber)
            .Select(season => new { season.SeasonNumber, season.Detail, Hits = season.Attacks.Count })
            .ToListAsync(Ct);
        return [.. seasons.Select(season => (season.SeasonNumber, season.Detail, season.Hits))];
    }

    private async Task<List<int>> SummarisedAsync(GuildRaidScenario guild) =>
        [.. (await SeasonsAsync(guild)).Where(season => season.Detail == GuildRaidSeasonDetail.Summary).Select(season => season.Season)];

    private async Task<GuildRaidSeasonId> SeasonIdAsync(GuildRaidScenario guild, int number)
    {
        await using var db = Db();
        return await db.GuildRaidSeasons.Where(season => season.Guild!.Tag == guild.Tag && season.SeasonNumber == number)
            .Select(season => season.Id).SingleAsync(Ct);
    }

    private async Task<GuildId> GuildIdAsync(GuildRaidScenario guild)
    {
        await using var db = Db();
        return await db.Guilds.Where(entity => entity.Tag == guild.Tag).Select(entity => entity.Id).SingleAsync(Ct);
    }

    private PlannerDbContext Db() => factory.Services.CreateScope().ServiceProvider.GetRequiredService<PlannerDbContext>();
}
