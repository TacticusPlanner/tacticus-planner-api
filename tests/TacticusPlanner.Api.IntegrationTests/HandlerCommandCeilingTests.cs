using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Goals;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.Teams;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.Teams;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;
using TacticusPlanner.TacticusApi.Models.Guild;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using TacticusPlanner.TacticusApi.Models.Shared;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Regression gate for optimize-api-handlers and rebuild-foundation-pre-launch: whole-request PostgreSQL
/// command counts per endpoint (including the caller's profile lookup), asserted as maxima so a handler cannot
/// silently grow more round trips.</summary>
public sealed class HandlerCommandCeilingTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const int ListGoals = 3;
    // Creation includes the per-type goal count behind GoalValidation.MaxGoalsPerType.
    private const int CreateGoal = 7;
    private const int CombinedOneSpec = 7;
    private const int CombinedThreeSpecs = 7;
    private const int CompleteGoal = 5;
    private const int DeleteGoal = 6;
    private const int ReorderGoals = 4;
    private const int EditGoal = 6;
    private const int LegendaryEventPlanMutation = 3;
    // Three more small reads than the single whole-season load they replace, in exchange for O(1) rows.
    private const int RaidStatus = 7;
    // Plus the automatic roster snapshot check: its savepoint, the setting, the profile lock and one recency read.
    private const int PlayerSync = 10;
    // The caller and guild checks, recording current members, players, last hits, assigned and synced names: the same
    // however many members or former players there are.
    private const int GuildPlayers = 10;
    // The raid reads: the caller's guild and members, the season, its hits, the guild's players, and for the summary
    // the stored seasons and the guild's privacy settings.
    private const int GuildRaidHits = 7;
    private const int GuildRaidSummary = 9;
    // The caller and guild checks, and the settings row with the player who saved last.
    private const int GuildRaidSettingsRead = 5;
    // The caller and guild checks, the season, and its modifiers: the same however many are stored.
    private const int GuildRaidModifiersRead = 6;
    // The caller and guild checks, the names, the players once, and the save: the same however many claims.
    private const int ConfirmGuildClaims = 8;
    // Teams: the caller lookup, then (writes) the profile lock, one count or set read, and one write or list read.
    private const int ListTeams = 2;
    private const int CreateTeam = 5;
    private const int UpdateTeam = 5;
    private const int DeleteTeam = 5;
    private const int ReorderTeams = 5;

    private static readonly CreateGoalRequest Rank = new(
        GoalEntityType.Character,
        "blackTerminator",
        GoalType.Rank,
        new CreateGoalConfigRequest(Rank: new RankTargetRequest(1, false, 0, 3, false, 0)),
        null);

    private static CreateCombinedGoalsRequest Combined(params CombinedGoalSpec[] goals) =>
        new(GoalEntityType.Character, "blackTerminator", null, [.. goals]);

    private static readonly CombinedGoalSpec Unlock = new(GoalType.Unlock, new CreateGoalConfigRequest(), []);
    private static readonly CombinedGoalSpec RankAfterUnlock = new(
        GoalType.Rank, new CreateGoalConfigRequest(Rank: new RankTargetRequest(0, false, 0, 15, false, 0)), [0]);
    private static readonly CombinedGoalSpec Ability = new(
        GoalType.Ability, new CreateGoalConfigRequest(Ability: new AbilityTargetRequest(0, 3, 0, 3)), []);

    [Fact]
    public async Task GetGoalsStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        await CreateAsync(client);
        AssertWithin(ListGoals, await client.GetAsync("/api/v1/goals", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CreateGoalStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        await CreateAsync(client);
        AssertWithin(CreateGoal, await client.PostGoalAsync(Rank with
        {
            Config = new CreateGoalConfigRequest(Rank: new RankTargetRequest(1, false, 0, 4, false, 0)),
        }));
    }

    [Fact]
    public async Task CombinedOneSpecStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        AssertWithin(CombinedOneSpec, await client.PostAsJsonAsync(
            "/api/v1/goals", Combined(Unlock), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CombinedThreeSpecsStayWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        AssertWithin(CombinedThreeSpecs, await client.PostAsJsonAsync(
            "/api/v1/goals", Combined(Unlock, RankAfterUnlock, Ability), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CompleteGoalStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var first = await CreateAsync(client);
        await CreateSecondAsync(client);

        // Completing the first goal leaves a gap that must be renumbered: the heaviest status path.
        var revision = (await client.ListGoalsAsync()).OrderRevision;
        AssertWithin(CompleteGoal, await client.PostAsJsonAsync(
            "/api/v1/goals/status", new UpdateGoalsStatusRequest([first.GoalId], GoalStatus.Completed, revision), ct));
    }

    [Fact]
    public async Task DeleteGoalStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        await CreateAsync(client);
        var second = await CreateSecondAsync(client);

        AssertWithin(DeleteGoal, await client.DeleteAsync(
            $"/api/v1/goals/{second.GoalId}", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EditGoalStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var first = await CreateAsync(client);
        await CreateSecondAsync(client);
        var revision = (await client.ListGoalsAsync()).OrderRevision;

        // Every section at once: the heaviest edit.
        AssertWithin(EditGoal, await client.EditGoalAsync(first.GoalId, new EditGoalRequest(
            Target: new UpdateGoalTargetRequest(first.Revision, new GoalTargetEditRequest(Rank: new RankEndTargetRequest(5, false, 0))),
            Details: new UpdateGoalRequest("notes", null),
            ProjectIds: first.ProjectIds,
            Priority: new EditGoalPriorityRequest(2, revision))));
    }

    [Fact]
    public async Task LegendaryEventPlanMutationStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        (await client.PutAsJsonAsync(
            "/api/v1/legendary-event-plans/votanUthar",
            new TacticusPlanner.Api.Features.LegendaryEventPlans.UpdateLegendaryEventPlanRequest(0, "first", false), ct))
            .EnsureSuccessStatusCode();

        AssertWithin(LegendaryEventPlanMutation, await client.PutAsJsonAsync(
            "/api/v1/legendary-event-plans/votanUthar",
            new TacticusPlanner.Api.Features.LegendaryEventPlans.UpdateLegendaryEventPlanRequest(1, "second", true), ct));
    }

    private static async Task<GoalDetailResponse> CreateSecondAsync(HttpClient client)
    {
        var response = await client.PostGoalAsync(Rank with
        {
            Config = new CreateGoalConfigRequest(Rank: new RankTargetRequest(1, false, 0, 4, false, 0)),
        });
        response.EnsureSuccessStatusCode();
        return (await response.ReadCreatedGoalAsync())!;
    }

    [Fact]
    public async Task ReorderGoalsStaysWithinCeiling()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var first = await CreateAsync(client);
        var second = await CreateSecondAsync(client);
        var list = (await client.GetFromJsonAsync<ListGoalsResponse>("/api/v1/goals", ct))!;

        AssertWithin(ReorderGoals, await client.PutAsJsonAsync(
            "/api/v1/goals/order", new UpdateGoalOrderRequest([second.GoalId, first.GoalId], list.OrderRevision), ct));
    }

    [Fact]
    public async Task RaidStatusStaysWithinCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"ceiling-token-{Guid.NewGuid()}";
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), $"C{Guid.NewGuid():N}"[..10], "Ceiling Guild", 10,
                (tacticusUserId, GuildRole.LEADER, 50, null)));
        (await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), ct)).EnsureSuccessStatusCode();
        factory.TacticusApi.ConfigureGuildRaidResponse(token, ActiveRaid());
        (await client.PostAsync("/api/v1/guild/raid-status/refresh", null, ct)).EnsureSuccessStatusCode();

        AssertWithin(RaidStatus, await client.GetAsync("/api/v1/guild/raid-status", ct));
    }

    [Fact]
    public async Task PlayerSyncStaysWithinCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        (await client.PutAsJsonAsync(
            "/api/v1/account/tacticus-integration", new UpdateTacticusIntegrationRequest(FakeTacticusApi.ValidKey, null), ct))
            .EnsureSuccessStatusCode();

        // The second sync is the steady-state path: the snapshot row already exists.
        (await client.PostAsync("/api/v1/player-data/sync", null, ct)).EnsureSuccessStatusCode();
        AssertWithin(PlayerSync, await client.PostAsync("/api/v1/player-data/sync", null, ct));
    }

    private static CreateTeamRequest Team(string name) =>
        new(name, [TeamMode.Horde], ["ultraCalgar", "ultraTitus", "ultraApothecary"], null, [], null, null, [], null, null);

    private static async Task<TeamResponse> CreateTeamAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/v1/teams", Team(name), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TeamResponse>(TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public async Task TeamEndpointsStayWithinCeilings()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var first = await CreateTeamAsync(client, "First team");

        AssertWithin(CreateTeam, await client.PostAsJsonAsync("/api/v1/teams", Team("Second team"), ct));
        AssertWithin(ListTeams, await client.GetAsync("/api/v1/teams", ct));
        var second = (await client.GetFromJsonAsync<ListTeamsResponse>("/api/v1/teams", ct))!.Teams[1];
        AssertWithin(UpdateTeam, await client.PutAsJsonAsync(
            $"/api/v1/teams/{first.Id}",
            new UpdateTeamRequest("Renamed team", first.Modes, first.CharacterIds, null, [], null, null, [], null, null, first.Revision),
            ct));
        AssertWithin(ReorderTeams, await client.PutAsJsonAsync(
            "/api/v1/teams/order", new UpdateTeamOrderRequest([second.Id, first.Id]), ct));
        AssertWithin(DeleteTeam, await client.DeleteAsync($"/api/v1/teams/{second.Id}", ct));
    }

    private static async Task<GoalDetailResponse> CreateAsync(HttpClient client)
    {
        var response = await client.PostGoalAsync(Rank);
        response.EnsureSuccessStatusCode();
        return (await response.ReadCreatedGoalAsync())!;
    }

    [Fact]
    public async Task GuildPlayersStayWithinCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"ceiling-token-{Guid.NewGuid()}";
        var tag = $"P{Guid.NewGuid():N}"[..10];
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), tag, "Ceiling Players", 10,
                [(tacticusUserId, GuildRole.LEADER, 50, null),
                    .. Enumerable.Range(0, 29).Select(_ => (Guid.NewGuid(), GuildRole.MEMBER, 30, (long?)null))]));
        (await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), ct)).EnsureSuccessStatusCode();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
            var guildId = await db.Guilds.Where(guild => guild.Tag == tag).Select(guild => guild.Id).SingleAsync(ct);
            await scope.ServiceProvider.GetRequiredService<GuildPlayerRegistry>().AddAsync(
                guildId,
                Enumerable.Range(0, 50).Select(_ => (
                    Domain.Profiles.TacticusUserIdHash.From(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray()),
                    (string?)"abcd")),
                ct);
        }

        var response = await client.GetAsync("/api/v1/guild/players", ct);
        Assert.Equal(80, (await response.Content.ReadFromJsonAsync<GuildPlayersResponse>(ct))!.Players.Count);
        AssertWithin(GuildPlayers, response);
    }

    [Fact]
    public async Task GuildRaidReadsStayWithinCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var token = $"ceiling-token-{Guid.NewGuid()}";
        var tag = $"H{Guid.NewGuid():N}"[..10];
        var roster = Enumerable.Range(0, 29).Select(_ => Guid.NewGuid()).Prepend(tacticusUserId).ToList();
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), tag, "Ceiling Raid", 10,
                [.. roster.Select((id, index) => (id, index == 0 ? GuildRole.LEADER : GuildRole.MEMBER, 50, (long?)null))]));
        (await client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), ct)).EnsureSuccessStatusCode();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
            var hashService = scope.ServiceProvider.GetRequiredService<Persistence.Encryption.IColumnHashService>();
            var guildId = await db.Guilds.Where(guild => guild.Tag == tag).Select(guild => guild.Id).SingleAsync(ct);
            var season = new Domain.GuildRaids.GuildRaidSeason
            {
                Id = Domain.GuildRaids.GuildRaidSeasonId.From(Guid.CreateVersion7()),
                GuildId = guildId,
                SeasonNumber = 114,
                SeasonConfigId = GuildRaidScenario.UncataloguedConfig,
                ObservedAt = DateTimeOffset.UtcNow,
            };
            for (var index = 0; index < 3000; index++)
            {
                var entry = new GuildRaidEntry
                {
                    UserId = roster[index % roster.Count],
                    Tier = 3,
                    Set = index % 5,
                    EncounterIndex = index % 3,
                    EncounterType = index % 3 == 0 ? EncounterType.Boss : EncounterType.SideBoss,
                    UnitId = $"guildBoss{index % 5}:1",
                    Rarity = index % 2 == 0 ? Rarity.Legendary : Rarity.Mythic,
                    RemainingHp = 1,
                    MaxHp = 1_000_000,
                    DamageDealt = 1000 + index,
                    DamageType = DamageType.Battle,
                    CompletedOn = 1_780_000_000 + index,
                    HeroDetails = [.. Enumerable.Range(0, 5).Select(hero => new GuildRaidUnit { UnitId = $"hero{(index + hero) % 9}", Power = 1 })],
                    GlobalConfigHash = "config",
                };
                Assert.True(GuildRaidEntryNormalizer.TryBuildPastAttack(entry, hashService, out var attack));
                season.Attacks.Add(attack);
            }

            db.GuildRaidSeasons.Add(season);
            await db.SaveChangesAsync(ct);
            await scope.ServiceProvider.GetRequiredService<GuildPlayerRegistry>().AddAsync(
                guildId, season.Attacks.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)).Distinct(), ct);
        }

        // Every boss at both rarities: the automatic pick (the loop) would cover only five of the ten sets.
        var everyBoss = string.Join(',', Enumerable.Range(0, 5).SelectMany(boss => new[] { $"guildBoss{boss}:Legendary", $"guildBoss{boss}:Mythic" }));
        var hits = await client.GetAsync($"/api/v1/guild/raid/seasons/114/hits?encounters=All&bosses={everyBoss}", ct);
        Assert.Equal(3000, (await hits.Content.ReadFromJsonAsync<GuildRaidHitsResponse>(ct))!.Hits.Count);
        AssertWithin(GuildRaidHits, hits);

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var summary = await client.GetAsync($"/api/v1/guild/raid/seasons/114/summary?encounters=All&bosses={everyBoss}", ct);
        Assert.Equal(30, (await summary.Content.ReadFromJsonAsync<GuildRaidSummaryResponse>(ct))!.Players!.Count);
        AssertWithin(GuildRaidSummary, summary);
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(5),
            "The summary of 3,000 hits took longer than its budget.");
    }

    [Fact]
    public async Task GuildRaidSettingsAndModifierReadsStayWithinCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var guild = await GuildRaidScenario.CreateAsync(factory, GuildRole.MEMBER);
        await guild.SeedSeasonAsync(114, []);
        (await guild.Leader.Client.PutAsJsonAsync("/api/v1/guild/raid/settings", new
        {
            revision = 0,
            firstPage = new { leaders = "overview", members = "loops" },
            hiddenPages = new { officers = Array.Empty<string>(), members = "damage".Split(',') },
            privacy = new { teamMinimumPlayers = 3, showNames = false },
            defaultFilter = new { bosses = (object[]?)null, encounters = "All", damage = "Battle", kills = "Exclude" },
        }, ct)).EnsureSuccessStatusCode();
        var encounters = GuildRaidEncounters.LegendaryAndMythic(factory.Services.GetRequiredService<IGameCatalogProvider>()
            .Current.RaidBossesView.Seasons["guild_boss_season_config_1"]);
        (await guild.Leader.Client.PutAsJsonAsync("/api/v1/guild/raid/seasons/114/modifiers", new
        {
            modifiers = encounters.Select(encounter => new
            {
                difficulty = encounter.Difficulty.ToString(),
                set = encounter.Set,
                encounterIndex = encounter.EncounterIndex,
                text = "Modifier",
            }),
        }, ct)).EnsureSuccessStatusCode();

        var settings = await guild.Leader.Client.GetAsync("/api/v1/guild/raid/settings", ct);
        Assert.NotNull((await settings.Content.ReadFromJsonAsync<GuildRaidSettingsResponse>(ct))!.UpdatedBy);
        AssertWithin(GuildRaidSettingsRead, settings);

        var modifiers = await guild.Leader.Client.GetAsync("/api/v1/guild/raid/seasons/latest/modifiers", ct);
        var read = (await modifiers.Content.ReadFromJsonAsync<GuildRaidModifiersResponse>(ct))!.Encounters;
        Assert.NotEmpty(encounters);
        Assert.Equal(
            encounters.Select(encounter => (encounter.Difficulty, encounter.Set, encounter.EncounterIndex)),
            read.Select(encounter => (encounter.Difficulty, encounter.Set, encounter.EncounterIndex)));
        Assert.All(read, encounter => Assert.Equal("Modifier", encounter.Text));
        AssertWithin(GuildRaidModifiersRead, modifiers);
    }

    [Fact]
    public async Task ConfirmingClaimsInBulkStaysWithinCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, leaderId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        var claimants = new List<Guid>();
        for (var index = 0; index < 6; index++)
        {
            claimants.Add((await GuildTestHelpers.CreateGuildReadyClientAsync(factory)).TacticusUserId);
        }

        var token = $"ceiling-token-{Guid.NewGuid()}";
        var tag = $"C{Guid.NewGuid():N}"[..10];
        factory.TacticusApi.ConfigureGuildResponse(
            token,
            FakeTacticusApi.BuildGuildResponse(
                Guid.NewGuid(), tag, "Ceiling Claims", 10,
                [(leaderId, GuildRole.LEADER, 50, null), .. claimants.Select(id => (id, GuildRole.MEMBER, 30, (long?)null))]));
        (await leader.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), ct)).EnsureSuccessStatusCode();

        var players = (await leader.GetFromJsonAsync<GuildPlayersResponse>("/api/v1/guild/players", ct))!.Players;
        var claims = players
            .Where(player => player.Member?.Claim is { State: GuildClaimStatus.Pending })
            .Select(player => new GuildClaimReference(player.Member!.GuildMemberId, player.Member.Claim!.ProfileClaimId))
            .ToList();
        Assert.Equal(6, claims.Count);

        var response = await leader.PostAsJsonAsync("/api/v1/guild/members/confirm", new ConfirmGuildClaimsRequest(claims), ct);
        Assert.Equal(6, (await response.Content.ReadFromJsonAsync<ConfirmGuildClaimsResponse>(ct))!.Confirmed.Count);
        AssertWithin(ConfirmGuildClaims, response);
    }

    private void AssertWithin(int ceiling, HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var actual = factory.CommandsFor(response);
        Assert.True(
            actual <= ceiling,
            $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri!.AbsolutePath}: {actual} commands, ceiling {ceiling}"
                + string.Concat(factory.CommandTextsFor(response).Select(text =>
                    Environment.NewLine + "  " + string.Concat(text.ReplaceLineEndings(" ").Take(140)))));
    }

    private GuildRaidResponse ActiveRaid()
    {
        var catalog = factory.Services.GetRequiredService<IGameCatalogProvider>().Current;
        var config = catalog.RaidBossesView.Seasons.OrderBy(pair => pair.Key, StringComparer.Ordinal).First();
        var tier = config.Value.Tiers[0];
        var set = tier.Sets[0];
        var boss = set.Encounters.First(encounter => encounter.EncounterType == "Boss");
        var maximumHp = catalog.RaidBossesView.Bosses
            .Single(unit => unit.UnitSetId == boss.UnitSetId)
            .StatProgression[boss.ProgressionIndex - 1].Health;
        return new GuildRaidResponse
        {
            Season = 77,
            SeasonConfigId = config.Key,
            Entries =
            [
                new GuildRaidEntry
                {
                    UserId = Guid.NewGuid(),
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
}
