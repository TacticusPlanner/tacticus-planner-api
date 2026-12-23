using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Api.Features.UserSettings;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.PlayerData.Chunks;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using Account = TacticusPlanner.Api.IntegrationTests.GuildRaidScenario.Account;
using Hit = TacticusPlanner.Api.IntegrationTests.GuildRaidScenario.Hit;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>The Readiness read (<c>guild-raid-readiness</c>).</summary>
public sealed class GuildRaidReadinessTests : IClassFixture<PlannerApiFactory>
{
    private readonly PlannerApiFactory factory;

    // The totals name the hour they were read in, so the clock stands still while a test compares them.
    public GuildRaidReadinessTests(PlannerApiFactory factory)
    {
        this.factory = factory;
        factory.Clock.StoppedAt = TimeProvider.System.GetUtcNow();
    }

    private DateTimeOffset Now => factory.Clock.GetUtcNow();

    private const string Url = "/api/v1/guild/raid/readiness";
    private const int TwelveHours = 43_200;

    private static readonly string[] HiddenOverview = ["overview"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALeaderReadsEveryCurrentMembersEstimate()
    {
        var guild = await SeededAsync();
        var (leader, member, pending) = (guild.Leader, guild.Members[0], guild.Members[1]);
        var upstreamCalls = factory.TacticusApi.GuildRaidCallCount(guild.Token);

        var readiness = await ReadAsync(leader.Client);

        // Stored data only: the read makes no Tacticus API call.
        Assert.Equal(upstreamCalls, factory.TacticusApi.GuildRaidCallCount(guild.Token));
        // The former player with a stored hit has no row.
        Assert.Equal(3, readiness.Players.Count);
        Assert.DoesNotContain(readiness.Players, row => row.Player.IsFormer);

        // Synced 3 hours ago at 3 of 3 and 1 of 1; one battle 2 hours ago in the live season, one in the season before
        // it an hour earlier than that but after the sync, and one bomb.
        var own = await RowAsync(guild, readiness, leader);
        Assert.Equal(GuildRaidReadinessState.Shared, own.State);
        Assert.Equal((1, 3, TwelveHours), (own.Tokens!.Current, own.Tokens.Max, own.Tokens.RegenSeconds));
        Assert.Equal((0, 1), (own.Bomb!.Current, own.Bomb.Max));
        Assert.Equal(["Z'Kar"], own.CompIds);

        // Synced below the maximum, and only hit before the sync.
        var shared = await RowAsync(guild, readiness, member);
        Assert.Equal((GuildRaidReadinessState.Shared, 2), (shared.State, shared.Tokens!.Current));
        Assert.Equal(shared.SyncedAt!.Value.AddHours(5), shared.Tokens.NextAt);
        Assert.Empty(shared.CompIds);

        // Synced data under a claim waiting for confirmation stays unread.
        AssertWithoutFigures(GuildRaidReadinessState.NoData, await RowAsync(guild, readiness, pending));

        var hour = new DateTimeOffset(readiness.AsOf.UtcDateTime.Date.AddHours(readiness.AsOf.UtcDateTime.Hour), TimeSpan.Zero);
        Assert.Equal(
            new GuildRaidReadinessTotals(3, 2, 0, 1, 3, 3, 9, 6, 0, 3, 2, 1, 0, 0, null, null, new(hour, hour.AddHours(1), 0, 0)),
            readiness.Totals);
    }

    [Fact]
    public async Task TheLevelDecidesWhatComesBack()
    {
        var guild = await SeededAsync();
        var whole = await ReadAsync(guild.Leader.Client);
        var member = guild.Members[0];

        var own = await ReadAsync(member.Client);
        Assert.True(Assert.Single(own.Players).Player.IsCaller);
        Assert.Equal(2, own.Players[0].Tokens!.Current);
        Assert.Equal(whole.Totals, own.Totals);

        // Waiting for confirmation: the totals only.
        var pending = await ReadAsync(guild.Members[1].Client);
        Assert.Empty(pending.Players);
        Assert.Equal(whole.Totals, pending.Totals);

        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "own")).EnsureSuccessStatusCode();
        var ownOnly = await ReadAsync(member.Client);
        Assert.True(Assert.Single(ownOnly.Players).Player.IsCaller);
        Assert.Null(ownOnly.Totals);

        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "none")).EnsureSuccessStatusCode();
        await AssertProblemAsync(await member.Client.GetAsync(Url, Ct), HttpStatusCode.Forbidden, "guildRaidAccessDenied");
    }

    [Fact]
    public async Task OptingOutHidesTheFiguresFromEveryoneElse()
    {
        var guild = await SeededAsync();
        var member = guild.Members[0];

        (await member.Client.PutAsJsonAsync("/api/v1/settings", new UpdateUserSettingsRequest(
            288, XpBookRarity.Legendary, 0, [UserPreference.GuildRaidHideReadiness]), Ct)).EnsureSuccessStatusCode();

        var seen = await ReadAsync(guild.Leader.Client);
        AssertWithoutFigures(GuildRaidReadinessState.NotShared, await RowAsync(guild, seen, member));
        Assert.Equal((1, 1, 1, 3), (seen.Totals!.SharedPlayers, seen.Totals.NotSharedPlayers, seen.Totals.TokensHeld, seen.Totals.TokenSlotsNotShared));

        var own = await ReadAsync(member.Client);
        var row = Assert.Single(own.Players);
        Assert.Equal((GuildRaidReadinessState.NotShared, 2), (row.State, row.Tokens!.Current));
        Assert.NotNull(row.Bomb);
        Assert.NotNull(row.SyncedAt);
        Assert.Equal(seen.Totals, own.Totals);
    }

    [Fact]
    public async Task AnOldSyncOrOneWithAnotherKeyIsNoData()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);
        var member = guild.Members[0];
        await guild.ConfirmAsync(member);
        await SyncPlayerAsync(guild.Leader, Now.AddDays(-15), Bucket(3, 3));
        var syncedAt = Now.AddHours(-1);
        await SyncPlayerAsync(member, syncedAt, Bucket(3, 3));

        var before = await ReadAsync(guild.Leader.Client);
        AssertWithoutFigures(GuildRaidReadinessState.NoData, await RowAsync(guild, before, guild.Leader));
        Assert.Equal(GuildRaidReadinessState.Shared, (await RowAsync(guild, before, member)).State);
        // The guild's hits were never read.
        Assert.Null(before.HitsObservedAt);

        // Saving a key moves the success time past the snapshot.
        await GuildRaidScenario.RelinkAsync(member);
        await SetSyncSucceededAsync(member, syncedAt.AddMinutes(1));
        AssertWithoutFigures(GuildRaidReadinessState.NoData, await RowAsync(guild, await ReadAsync(guild.Leader.Client), member));
    }

    [Fact]
    public async Task ARoleWithoutTheOverviewReadsItsOwnRowOnly()
    {
        var guild = await SeededAsync();
        var whole = await ReadAsync(guild.Leader.Client);
        (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "wholeGuild", "wholeGuild")).EnsureSuccessStatusCode();

        // By default Members don't see the Overview.
        var own = await ReadAsync(guild.Members[0].Client);
        Assert.True(Assert.Single(own.Players).Player.IsCaller);
        Assert.Equal(whole.Totals, own.Totals);

        await SetHiddenFromMembersAsync(guild, []);
        Assert.Equal(whole.Players.Count, (await ReadAsync(guild.Members[0].Client)).Players.Count);

        await SetHiddenFromMembersAsync(guild, HiddenOverview);
        Assert.Single((await ReadAsync(guild.Members[0].Client)).Players);
        Assert.Equal(whole.Players.Count, (await ReadAsync(guild.Leader.Client)).Players.Count);
    }

    private static async Task SetHiddenFromMembersAsync(GuildRaidScenario guild, string[] pages)
    {
        var revision = (await guild.Leader.Client.GetFromJsonAsync<GuildRaidSettingsResponse>("/api/v1/guild/raid/settings", Ct))!.Revision;
        (await guild.Leader.Client.PutAsJsonAsync("/api/v1/guild/raid/settings", new
        {
            revision,
            firstPage = new { leaders = "overview", members = "yourOverview" },
            hiddenPages = new { officers = Array.Empty<string>(), members = pages },
            privacy = new { teamMinimumPlayers = 3, showNames = false },
            defaultFilter = new { bosses = (object?)null, encounters = "All", damage = "Battle", kills = "Exclude" },
        }, Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task HitsObservedAtIsTheLastSuccessfulRaidRead()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        var observedAt = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        await SetHitsObservedAsync(guild, observedAt);

        Assert.Equal(observedAt, (await ReadAsync(guild.Leader.Client)).HitsObservedAt);
    }

    [Fact]
    public async Task TheHitsTellTheFiguresOfAMemberWithoutASync()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER, UpstreamRole.MEMBER);
        var (bomber, idle) = (guild.Members[0], guild.Members[1]);
        var bombedAt = Now.AddHours(-17);
        await guild.SeedSeasonAsync(114, [
            new Hit(bomber.TacticusUserId, 300, StartedAt: bombedAt, DamageType: DamageType.Bomb),
            new Hit(idle.TacticusUserId, 300, StartedAt: bombedAt.AddHours(-2), DamageType: DamageType.Bomb),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await SetHitsObservedAsync(guild, Now);

        var readiness = await ReadAsync(guild.Leader.Client);

        var spent = await RowAsync(guild, readiness, bomber);
        Assert.Equal((GuildRaidReadinessState.Shared, 0), (spent.State, spent.Bomb!.Current));
        Assert.Null(spent.SyncedAt);
        // Seen for 17 hours without a battle: at least the one token that came back since.
        Assert.Equal((1, 3), (spent.Tokens!.Current, spent.Tokens.AtMost));
        Assert.Equal(bombedAt.AddHours(18), spent.Bomb.NextAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal(1, (await RowAsync(guild, readiness, idle)).Bomb!.Current);
        // The Leader is new on the roster and never made a hit.
        var leader = await RowAsync(guild, readiness, guild.Leader);
        Assert.Equal((0, 3), (leader.Tokens!.Current, leader.Tokens.AtMost));
        Assert.Equal((3, 2, 1), (readiness.Totals!.BombPlayers, readiness.Totals.BombsReady, readiness.Totals.BombsAssumed));
    }

    [Fact]
    public async Task BurnedTokensCountFromTheSeasonsStart()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        var calendar = GuildRaidSeasonCalendar.From(factory.Services.GetRequiredService<IGameCatalogProvider>())!;
        var season = calendar.SeasonAtAnchor
            + (int)Math.Floor((Now - calendar.Anchor).TotalDays / calendar.IntervalDays);
        var start = calendar.StartsAt(season);
        await guild.SeedSeasonAsync(
            season, [new Hit(guild.Leader.TacticusUserId, 7, StartedAt: start)],
            seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await SetHitsObservedAsync(guild, Now);

        var readiness = await ReadAsync(guild.Leader.Client);

        // One hit at the start: full again after 12 hours, or after 36 if it was the last token.
        var end = calendar.EndsAt(season) < readiness.AsOf ? calendar.EndsAt(season) : readiness.AsOf;
        double After(int hours) => Math.Max(0, ((end - start).TotalHours - hours) / 12);
        var burned = (await RowAsync(guild, readiness, guild.Leader)).Burned!;
        Assert.Equal(After(36), burned.Least, 0.001);
        Assert.Equal(After(12), burned.Most, 0.001);
        Assert.Equal(new GuildRaidSeasonBurned(season, burned.Least, burned.Most), readiness.Totals!.Burned);
    }

    [Fact]
    public async Task BombDamageAndActivePlayersComeFromTheGuildsRecentHits()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory);
        // Both days' hits fall in the current hour of the day, whenever the test runs.
        var now = Now;
        var at = new DateTimeOffset(now.UtcDateTime.Date.AddHours(now.UtcDateTime.Hour), TimeSpan.Zero).AddDays(-2);
        Hit Bomb(int damage, int index) => new(
            guild.Leader.TacticusUserId, damage, StartedAt: at.AddMinutes(index), DamageType: DamageType.Bomb);
        // Ten hits of 1,000 to 1,900; a killing blow of 5 and a battle change nothing.
        await guild.SeedSeasonAsync(114, [
            .. Enumerable.Range(0, 10).Select(index => Bomb(1_000 + (index * 100), index)),
            Bomb(5, 20) with { RemainingHp = 0 },
            new Hit(guild.Leader.TacticusUserId, 7, StartedAt: at.AddDays(-1)),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await SetHitsObservedAsync(guild, now);

        var readiness = await ReadAsync(guild.Leader.Client);

        Assert.Equal(new GuildRaidBombDamage(1_000, 1_900), readiness.Totals!.BombDamage);
        var active = readiness.Totals.ActiveNow;
        Assert.Equal(new GuildRaidActiveBombs(at.AddDays(2), at.AddDays(2).AddHours(1), 1, 1), active);
    }

    private async Task SetHitsObservedAsync(GuildRaidScenario guild, DateTimeOffset observedAt)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        db.GuildRaidSyncStates.Add(new GuildRaidSyncState
        {
            GuildId = await db.Guilds.Where(entity => entity.Tag == guild.Tag).Select(entity => entity.Id).SingleAsync(Ct),
            State = GuildRaidObservationState.NoActiveSeason,
            ObservedAt = observedAt,
            LastAttemptedAt = observedAt.AddHours(1),
        });
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task UnprovisionedAndUnlinkedCallersCannotRead()
    {
        var unprovisioned = factory.CreateClient();
        unprovisioned.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.SubjectHeader, $"raid-readiness-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, (await unprovisioned.GetAsync(Url, Ct)).StatusCode);

        var (unlinked, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        await AssertProblemAsync(await unlinked.GetAsync(Url, Ct), HttpStatusCode.Conflict, "guildNotLinked");
    }

    /// <summary>A Leader and a confirmed Member with synced data, a pending Member with synced data, and hits in two
    /// seasons, a former player's among them.</summary>
    private async Task<GuildRaidScenario> SeededAsync()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER, UpstreamRole.MEMBER);
        await guild.ConfirmAsync(guild.Members[0]);
        var now = Now;
        await SyncPlayerAsync(guild.Leader, now.AddHours(-3), Bucket(3, 3));
        await SyncPlayerAsync(guild.Members[0], now.AddHours(-3), Bucket(2, 3, nextIn: 5 * 3600), bombs: Bucket(1, 1));
        await SyncPlayerAsync(guild.Members[1], now.AddHours(-3), Bucket(3, 3));
        string[] zkar = ["thousDaemonPrince", "tyranNeurothrope", "titus"];
        await guild.SeedSeasonAsync(113, [
            new Hit(guild.Leader.TacticusUserId, 100, StartedAt: now.AddHours(-2.5), Heroes: zkar),
            new Hit(Guid.NewGuid(), 100, StartedAt: now.AddHours(-2)),
        ], final: true, seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        await guild.SeedSeasonAsync(114, [
            new Hit(guild.Leader.TacticusUserId, 200, StartedAt: now.AddHours(-2)),
            new Hit(guild.Leader.TacticusUserId, 300, StartedAt: now.AddHours(-1), DamageType: DamageType.Bomb),
            new Hit(guild.Members[0].TacticusUserId, 400, StartedAt: now.AddHours(-4)),
        ], seasonConfigId: GuildRaidScenario.UncataloguedConfig);
        return guild;
    }

    /// <summary>Stores player data for <paramref name="account"/> as a sync at <paramref name="syncedAt"/> would.</summary>
    private async Task SyncPlayerAsync(
        Account account, DateTimeOffset syncedAt, TokenBucketRecord tokens, TokenBucketRecord? bombs = null)
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
            db.PlayerDataSnapshots.Add(new PlayerDataSnapshot
            {
                Id = await ProfileIdAsync(db, account),
                SyncedAt = syncedAt,
                LiveProgress = new LiveProgressChunk
                {
                    GameModeTokens = new GameModeTokensChunk
                    {
                        GuildRaid = new GuildRaidTokensRecord { Tokens = tokens, BombTokens = bombs ?? Bucket(1, 1) },
                    },
                },
            });
            await db.SaveChangesAsync(Ct);
        }

        await SetSyncSucceededAsync(account, syncedAt);
    }

    private async Task SetSyncSucceededAsync(Account account, DateTimeOffset succeededAt)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileId = await ProfileIdAsync(db, account);
        Assert.Equal(1, await db.TacticusIntegrations.IgnoreQueryFilters()
            .Where(integration => integration.Id == profileId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(integration => integration.TacticusSyncLastSucceededAt, succeededAt), Ct));
    }

    private static async Task<Domain.Profiles.ProfileId> ProfileIdAsync(PlannerDbContext db, Account account)
    {
        var suffix = account.TacticusUserId.ToString();
        var linked = await db.GuildMembers.Where(member => member.ProfileId != null)
            .Select(member => new { member.TacticusUserId, member.ProfileId }).ToListAsync(Ct);
        return linked.Single(member => member.TacticusUserId.Value == suffix).ProfileId!.Value;
    }

    private static TokenBucketRecord Bucket(int current, int max, int nextIn = 0) =>
        new() { Current = current, Max = max, NextTokenInSeconds = nextIn, RegenDelayInSeconds = TwelveHours };

    private static async Task<GuildRaidReadinessRow> RowAsync(
        GuildRaidScenario guild, GuildRaidReadinessResponse readiness, Account account)
    {
        var playerId = (await GuildTestHelpers.PlayerOfAsync(guild.Leader.Client, account.TacticusUserId)).PlayerId;
        return readiness.Players.Single(row => row.Player.PlayerId == playerId);
    }

    private static void AssertWithoutFigures(GuildRaidReadinessState state, GuildRaidReadinessRow row)
    {
        Assert.Equal(state, row.State);
        Assert.Null(row.SyncedAt);
        Assert.Null(row.Tokens);
        Assert.Null(row.Bomb);
    }

    private static async Task<GuildRaidReadinessResponse> ReadAsync(HttpClient client)
    {
        var response = await client.GetAsync(Url, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuildRaidReadinessResponse>(Ct))!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string issueCode)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"{issueCode}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
