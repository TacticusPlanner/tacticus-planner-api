using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.StagingTransfer;
using TacticusPlanner.Domain.EventShops;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.GuildWars;
using TacticusPlanner.Domain.LegendaryEvents;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.PlayerData.Chunks;
using TacticusPlanner.Domain.Projects;
using TacticusPlanner.Domain.RosterSnapshots;
using TacticusPlanner.Domain.Teams;
using TacticusPlanner.Domain.UserSettings;
using TacticusPlanner.GameDomain;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>
/// Production (source) and staging (target) as two hosts with their own databases. The target's
/// staging-transfer HTTP client is wired to the source's in-memory server, so the real client, service-key
/// check, code sealing, export and import all run end to end.
/// </summary>
public sealed class StagingTransferEndpointTests : IAsyncDisposable
{
    private const string ServiceKey = "test-staging-transfer-service-key";

    private readonly PlannerApiFactory source = new();
    private readonly PlannerApiFactory target = new();

    public StagingTransferEndpointTests()
    {
        source.ExtraSettings["StagingTransfer:ServiceKey"] = ServiceKey;

        target.ExtraSettings["StagingTransfer:ServiceKey"] = ServiceKey;
        target.ExtraSettings["StagingTransfer:SourceBaseUrl"] = "http://localhost/";
        target.ExtraServices = services => services
            .AddHttpClient(StagingTransferSourceClient.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => source.Server.CreateHandler());
    }

    public async ValueTask DisposeAsync()
    {
        await source.DisposeAsync();
        await target.DisposeAsync();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImportReplacesStagingDataWithTheProductionProfile()
    {
        var sourceSubject = $"prod-{Guid.NewGuid()}";
        var sourceClient = await GoalsTestHelpers.CreateProvisionedClientAsync(source, sourceSubject);
        var seeded = await SeedSourceAsync(sourceSubject);

        var targetSubject = $"stg-{Guid.NewGuid()}";
        var targetClient = await GoalsTestHelpers.CreateProvisionedClientAsync(target, targetSubject);
        var staleGoalIds = await GoalsTestHelpers.SeedRankGoalsAsync(target, targetSubject, 2, GoalStatus.Completed);
        await SeedStaleEventShopPlansAsync(targetSubject);
        var staleTeamIds = await SeedStaleTeamsAsync(targetSubject);
        await SeedStaleLinkSyncStateAsync(targetSubject);

        var codeResponse = await sourceClient.PostAsync("/api/v1/account/staging-transfer-code", null, Ct);
        codeResponse.EnsureSuccessStatusCode();
        var code = await codeResponse.Content.ReadFromJsonAsync<CreateStagingTransferCodeResponse>(Ct);
        Assert.NotNull(code);

        var importResponse = await targetClient.PostAsJsonAsync(
            "/api/v1/account/import-from-production", new ImportFromProductionRequest(code.Code), Ct);
        importResponse.EnsureSuccessStatusCode();
        var counts = await importResponse.Content.ReadFromJsonAsync<ImportFromProductionResponse>(Ct);
        // Two projects: the seeded one and the Default project provisioned with the production account.
        Assert.Equal(new ImportFromProductionResponse(2, 2, 1, 1, 1, 1, 3, 2, true, true), counts);

        using var scope = target.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profile = await db.Profiles.IgnoreQueryFilters().AsNoTracking().FirstAsync(entity => entity.Subject == targetSubject, Ct);
        var goals = await db.Goals.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct);

        Assert.DoesNotContain(goals, goal => staleGoalIds.Contains(goal.Id.Value));
        Assert.Equal(2, goals.Count);
        Assert.DoesNotContain(goals, goal => goal.Id == seeded.ParentGoalId || goal.Id == seeded.ChildGoalId);
        var parent = Assert.Single(goals, goal => goal.EntityId == "blackTerminator");
        var child = Assert.Single(goals, goal => goal.EntityId == "ultramarinesCalgar");
        Assert.Equal(GoalStatus.Active, parent.Status);
        Assert.Equal(1, parent.GlobalPriority);
        Assert.Equal("prod notes", parent.Notes);
        Assert.Equal(12, parent.Config.Rank!.End);
        Assert.Equal([parent.Id.Value], child.DependsOn);

        var projects = await db.Projects.IgnoreQueryFilters().AsNoTracking()
            .Include(entity => entity.ProjectGoals)
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct);
        Assert.Single(projects, entity => entity.Type == ProjectType.Default);
        var project = Assert.Single(projects, entity => entity.Type == ProjectType.Custom);
        Assert.Equal("Prod project", project.Name);
        Assert.Equal(
            [parent.Id, child.Id],
            project.ProjectGoals.OrderBy(link => link.CreatedAt).Select(link => link.GoalId).ToList());

        var plan = Assert.Single(await db.LegendaryEventPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct));
        Assert.Equal("testEvent", plan.EventId);
        Assert.Equal("Alpha team", Assert.Single(plan.Teams).Name);

        // The staging plans seeded before the import (one for another event, one for the same event) are gone.
        var eventShopPlan = Assert.Single(await db.EventShopPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct));
        Assert.Equal(("october-2026", "1"), (eventShopPlan.EventId, eventShopPlan.CatalogVersion));
        Assert.Equal(2, eventShopPlan.Entries.Count);
        var entry = Assert.Single(eventShopPlan.Entries, entity => entity.Day == "THU");
        Assert.Equal((1, "THU", 1, "shards_astraYarrick", 2, 1, (string?)null), (entry.Week, entry.Day, entry.SlotIndex, entry.RewardType, entry.Quantity, entry.PurchasedQuantity, entry.DraftAlliance));
        var draft = Assert.Single(eventShopPlan.Entries, entity => entity.Day == "FRI");
        Assert.Equal(("draft_legendary", "xenos"), (draft.RewardType, draft.DraftAlliance));

        var record = Assert.Single(await db.LegendaryEventRunRecords.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct));
        Assert.Equal(1234, record.Points);

        var snapshot = Assert.Single(await db.PersonalRosterSnapshots.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct));
        Assert.Equal(("Before LE", RosterSnapshotSource.Manual, seeded.SnapshotTakenAt),
            (snapshot.Name, snapshot.Source, snapshot.TakenAt));
        Assert.Equal("ultraCalgar", Assert.Single(snapshot.Roster.Characters).UnitId.Value);
        Assert.Equal(1, snapshot.CharacterCount);

        var teams = await db.Teams.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).OrderBy(entity => entity.SortOrder).ToListAsync(Ct);
        Assert.Equal(
            [("First team", 1, (string?)null), ("V1 team", 2, "gw ultras"), ("Third team", 3, null)],
            teams.Select(team => (team.Name, team.SortOrder, team.ImportKey)));
        Assert.DoesNotContain(teams, team => seeded.TeamIds.Contains(team.Id));
        // The staging teams seeded before the import, one sharing a production team's name, are gone.
        Assert.DoesNotContain(teams, team => staleTeamIds.Contains(team.Id));
        Assert.Equal(["ultraCalgar", "ultraTitus"], teams[0].CharacterIds);
        Assert.Equal((1, "prod notes"), (teams[0].FlexStartIndex, teams[0].Notes));
        Assert.Equal((1, TeamRarityCap.Legendary), (teams[0].MowFlexStartIndex, teams[0].RarityCap));
        Assert.Equal([TeamMode.WarDefense], teams[0].Modes);

        var wars = await db.GuildWars.IgnoreQueryFilters().AsNoTracking().Include(entity => entity.Attacks)
            .Where(entity => entity.ProfileId == profile.Id).OrderBy(entity => entity.StartedAt).ToListAsync(Ct);
        Assert.Equal(
            [("guildWarSeasonA", 4, seeded.WarStartedAt, (DateTimeOffset?)seeded.WarStartedAt.AddDays(7), 2),
                ("guildWarSeasonB", 5, seeded.WarStartedAt.AddDays(7), null, 1)],
            wars.Select(war => (war.SeasonId, war.BattlefieldLevel, war.StartedAt, war.EndedAt, war.Attacks.Count)));
        Assert.DoesNotContain(wars, war => seeded.WarIds.Contains(war.Id));
        Assert.All(wars.SelectMany(war => war.Attacks), attack => Assert.Equal(profile.Id, attack.ProfileId));
        Assert.Equal(["Armoury", "Bastion"], wars[0].OrderedAttacks().Select(attack => attack.ZoneId));
        var attack = Assert.Single(wars[1].Attacks);
        Assert.Equal((2, GuildWarRarity.Epic, GuildWarAttackResult.Won, "Slow start."), (attack.Slot, attack.RarityCap, attack.Result, attack.Notes));
        Assert.Equal(["ultraDreadnought"], attack.LostUnitIds);
        Assert.Equal(["ultraCalgar", "ultraDreadnought"], attack.Lineup.UnitIds());
        Assert.Equal((UnitRank.Diamond3, 50), (attack.Lineup.Characters[0].Rank, attack.Lineup.Characters[0].XpLevel));
        Assert.Equal("tauAunShi", Assert.Single(attack.Enemy!.Characters).UnitId);
        Assert.Equal(GuildWarEnemyUnitState.Killed, attack.Enemy.Characters[0].State);

        var settings = await db.UserSettings.IgnoreQueryFilters().AsNoTracking().FirstAsync(entity => entity.Id == profile.Id, Ct);
        Assert.Equal(538, settings.Settings.DailyEnergy);

        var overrides = await db.PlayerDataOverrides.IgnoreQueryFilters().AsNoTracking().FirstAsync(entity => entity.Id == profile.Id, Ct);
        Assert.Equal("Xenos", Assert.Single(overrides.OnslaughtProgressOverrides).Alliance);

        // The current war's last Link sync is kept; the staging sync state described the replaced data, so it is gone.
        Assert.Equal(("guild_war_1", 12), (wars[1].GameWarId, wars[1].Sync!.TokensUsed));
        Assert.Equal(["ultraCalgar"], wars[1].Sync!.UnitIds);
        Assert.False(await db.LinkSyncStates.IgnoreQueryFilters().AnyAsync(entity => entity.Id == profile.Id, Ct));
    }

    /// <summary>A staging Link sync state the import must clear: it describes the wars and overrides it replaces.</summary>
    private async Task SeedStaleLinkSyncStateAsync(string subject)
    {
        using var scope = target.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileId = (await db.Profiles.IgnoreQueryFilters().FirstAsync(entity => entity.Subject == subject, Ct)).Id;
        db.LinkSyncStates.Add(new LinkSyncState
        {
            Id = profileId,
            SyncedAt = DateTimeOffset.UtcNow,
            FileWrittenAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task ImportKeepsV1ImportedRosterSnapshots()
    {
        // A V1-imported snapshot must carry its import key; dropping it in the bundle failed the whole import.
        var sourceSubject = $"prod-{Guid.NewGuid()}";
        var sourceClient = await GoalsTestHelpers.CreateProvisionedClientAsync(source, sourceSubject);
        using (var scope = source.Services.CreateScope())
        {
            var sourceDb = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
            var sourceProfileId = (await sourceDb.Profiles.IgnoreQueryFilters().FirstAsync(entity => entity.Subject == sourceSubject, Ct)).Id;
            sourceDb.PersonalRosterSnapshots.Add(PersonalRosterSnapshot.Create(
                sourceProfileId,
                "From V1",
                RosterSnapshotSource.V1Import,
                new RosterSnapshot { TakenAt = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero), CatalogVersion = "1" },
                "v1:snapshot-1"));
            await sourceDb.SaveChangesAsync(Ct);
        }

        var targetSubject = $"stg-{Guid.NewGuid()}";
        var targetClient = await GoalsTestHelpers.CreateProvisionedClientAsync(target, targetSubject);
        var codeResponse = await sourceClient.PostAsync("/api/v1/account/staging-transfer-code", null, Ct);
        var code = await codeResponse.Content.ReadFromJsonAsync<CreateStagingTransferCodeResponse>(Ct);

        var importResponse = await targetClient.PostAsJsonAsync(
            "/api/v1/account/import-from-production", new ImportFromProductionRequest(code!.Code), Ct);
        importResponse.EnsureSuccessStatusCode();

        using var targetScope = target.Services.CreateScope();
        var db = targetScope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profile = await db.Profiles.IgnoreQueryFilters().AsNoTracking().FirstAsync(entity => entity.Subject == targetSubject, Ct);
        var snapshot = Assert.Single(await db.PersonalRosterSnapshots.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct));
        Assert.Equal(("From V1", RosterSnapshotSource.V1Import, "v1:snapshot-1"),
            (snapshot.Name, snapshot.Source, snapshot.ImportKey));
    }

    [Fact]
    public async Task ImportClearsStagingEventShopPlansWhenProductionHasNone()
    {
        var sourceSubject = $"prod-{Guid.NewGuid()}";
        var sourceClient = await GoalsTestHelpers.CreateProvisionedClientAsync(source, sourceSubject);
        var targetSubject = $"stg-{Guid.NewGuid()}";
        var targetClient = await GoalsTestHelpers.CreateProvisionedClientAsync(target, targetSubject);
        await SeedStaleEventShopPlansAsync(targetSubject);
        await SeedStaleTeamsAsync(targetSubject);

        var codeResponse = await sourceClient.PostAsync("/api/v1/account/staging-transfer-code", null, Ct);
        var code = await codeResponse.Content.ReadFromJsonAsync<CreateStagingTransferCodeResponse>(Ct);
        var importResponse = await targetClient.PostAsJsonAsync(
            "/api/v1/account/import-from-production", new ImportFromProductionRequest(code!.Code), Ct);
        importResponse.EnsureSuccessStatusCode();
        var counts = await importResponse.Content.ReadFromJsonAsync<ImportFromProductionResponse>(Ct);
        Assert.Equal((0, 0), (counts!.EventShopPlans, counts.Teams));

        using var scope = target.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profile = await db.Profiles.IgnoreQueryFilters().AsNoTracking().FirstAsync(entity => entity.Subject == targetSubject, Ct);
        Assert.Empty(await db.EventShopPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct));
        Assert.Empty(await db.Teams.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.ProfileId == profile.Id).ToListAsync(Ct));
    }

    [Fact]
    public async Task ImportRejectsAnInvalidCode()
    {
        var targetClient = await GoalsTestHelpers.CreateProvisionedClientAsync(target);

        var response = await targetClient.PostAsJsonAsync(
            "/api/v1/account/import-from-production", new ImportFromProductionRequest("TP1-not-a-real-code"), Ct);

        await response.AssertFieldRejectedAsync("code");
    }

    [Fact]
    public async Task ExportRefusesAWrongServiceKey()
    {
        var sourceClient = await GoalsTestHelpers.CreateProvisionedClientAsync(source);
        var codeResponse = await sourceClient.PostAsync("/api/v1/account/staging-transfer-code", null, Ct);
        var code = await codeResponse.Content.ReadFromJsonAsync<CreateStagingTransferCodeResponse>(Ct);

        var anonymous = source.CreateClient();
        anonymous.DefaultRequestHeaders.Add(PlannerTestAuthenticationHandler.NoAuthHeader, "1");
        anonymous.DefaultRequestHeaders.Add(StagingTransferOptions.ServiceKeyHeaderName, "wrong-key");
        var response = await anonymous.PostAsJsonAsync(
            "/api/v1/" + ExportForStagingEndpoint.Route, new ExportForStagingRequest(code!.Code), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EachSideServesOnlyItsOwnEndpoints()
    {
        var sourceClient = await GoalsTestHelpers.CreateProvisionedClientAsync(source);
        var targetClient = await GoalsTestHelpers.CreateProvisionedClientAsync(target);

        var importOnSource = await sourceClient.PostAsJsonAsync(
            "/api/v1/account/import-from-production", new ImportFromProductionRequest("TP1-x"), Ct);
        var codeOnTarget = await targetClient.PostAsync("/api/v1/account/staging-transfer-code", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, importOnSource.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, codeOnTarget.StatusCode);
    }

    private sealed record SeededSource(
        GoalId ParentGoalId,
        GoalId ChildGoalId,
        DateTimeOffset SnapshotTakenAt,
        IReadOnlyList<TeamId> TeamIds,
        DateTimeOffset WarStartedAt,
        IReadOnlyList<GuildWarId> WarIds);

    /// <summary>Staging plans the import must replace: one for an event production has no plan for, one for the
    /// same event production has.</summary>
    private async Task SeedStaleEventShopPlansAsync(string subject)
    {
        using var scope = target.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileId = (await db.Profiles.IgnoreQueryFilters().FirstAsync(entity => entity.Subject == subject, Ct)).Id;
        foreach (var eventId in new[] { "june-2026", "october-2026" })
        {
            db.EventShopPlans.Add(new EventShopPlan
            {
                Id = EventShopPlanId.From(Guid.CreateVersion7()),
                ProfileId = profileId,
                EventId = eventId,
                CatalogVersion = "0",
                Entries = [new EventShopCartEntry { Week = 1, Day = "MON", SlotIndex = 0, RewardType = "gold", Quantity = 1, PurchasedQuantity = 0 }],
            });
        }

        await db.SaveChangesAsync(Ct);
    }

    /// <summary>Staging teams the import must replace: one named like a production team, one only staging has.</summary>
    private async Task<IReadOnlyList<TeamId>> SeedStaleTeamsAsync(string subject)
    {
        using var scope = target.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileId = (await db.Profiles.IgnoreQueryFilters().FirstAsync(entity => entity.Subject == subject, Ct)).Id;
        Team StaleTeam(string name, int position) => Team.Create(
            profileId,
            new TeamDraft(name, [TeamMode.Horde], ["ultraCalgar", "ultraTitus", "ultraApothecary"], null, [], null, [], null),
            position);
        var teams = new[] { StaleTeam("First team", 1), StaleTeam("Staging only", 2) };
        db.Teams.AddRange(teams);
        await db.SaveChangesAsync(Ct);
        return [.. teams.Select(team => team.Id)];
    }

    private async Task<SeededSource> SeedSourceAsync(string subject)
    {
        using var scope = source.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileId = (await db.Profiles.IgnoreQueryFilters().FirstAsync(entity => entity.Subject == subject, Ct)).Id;

        var parent = new Goal(GoalEntityType.Character, "blackTerminator", GoalType.Rank)
        {
            Id = GoalId.From(Guid.CreateVersion7()),
            ProfileId = profileId,
            Status = GoalStatus.Active,
            GlobalPriority = 1,
            Notes = "prod notes",
            Config = new GoalConfig { Rank = new RankTarget { Start = 3, End = 12 } },
        };
        var child = new Goal(GoalEntityType.Character, "ultramarinesCalgar", GoalType.Rank)
        {
            Id = GoalId.From(Guid.CreateVersion7()),
            ProfileId = profileId,
            Status = GoalStatus.Completed,
            Config = new GoalConfig { Rank = new RankTarget { Start = 0, End = 15 } },
            DependsOn = [Guid.NewGuid()],
        };
        child.DependsOn.Add(parent.Id.Value);
        db.Goals.AddRange(parent, child);

        var project = new Project
        {
            Id = ProjectId.From(Guid.CreateVersion7()),
            ProfileId = profileId,
            Name = "Prod project",
            Status = ProjectStatus.Active,
            Type = ProjectType.Custom,
        };
        var linkedAt = DateTimeOffset.UtcNow;
        project.ProjectGoals.Add(new ProjectGoal { ProjectId = project.Id, GoalId = parent.Id, CreatedAt = linkedAt });
        project.ProjectGoals.Add(new ProjectGoal { ProjectId = project.Id, GoalId = child.Id, CreatedAt = linkedAt.AddSeconds(1) });
        db.Projects.Add(project);

        db.LegendaryEventPlans.Add(new LegendaryEventPlan
        {
            Id = LegendaryEventPlanId.From(Guid.CreateVersion7()),
            ProfileId = profileId,
            EventId = "testEvent",
            CatalogVersion = "1",
            Teams = [new LegendaryEventTeamRecord { Id = LegendaryEventTeamId.From(Guid.CreateVersion7()), LaneId = "alpha", Name = "Alpha team" }],
        });
        db.EventShopPlans.Add(new EventShopPlan
        {
            Id = EventShopPlanId.From(Guid.CreateVersion7()),
            ProfileId = profileId,
            EventId = "october-2026",
            CatalogVersion = "1",
            Entries =
            [
                new EventShopCartEntry { Week = 1, Day = "THU", SlotIndex = 1, RewardType = "shards_astraYarrick", Quantity = 2, PurchasedQuantity = 1 },
                new EventShopCartEntry { Week = 1, Day = "FRI", SlotIndex = 2, RewardType = "draft_legendary", Quantity = 1, PurchasedQuantity = 0, DraftAlliance = "xenos" },
            ],
        });
        db.LegendaryEventRunRecords.Add(new LegendaryEventRunRecord
        {
            Id = LegendaryEventRunRecordId.From(Guid.CreateVersion7()),
            ProfileId = profileId,
            EventId = "testEvent",
            Run = 1,
            StartedAt = linkedAt,
            ProgressAt = linkedAt,
            CatalogVersion = "1",
            Points = 1234,
        });
        var takenAt = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        db.PersonalRosterSnapshots.Add(PersonalRosterSnapshot.Create(
            profileId,
            "Before LE",
            RosterSnapshotSource.Manual,
            new RosterSnapshot
            {
                TakenAt = takenAt,
                CatalogVersion = "1",
                Characters = [new PlayerCharacterRecord { UnitId = UnitId.From("ultraCalgar"), Rank = (UnitRank)12 }],
            }));
        db.UserSettings.Add(new UserSettings { Id = profileId, Settings = new UserSettingsData { DailyEnergy = 538 } });
        db.PlayerDataOverrides.Add(new PlayerDataOverride
        {
            Id = profileId,
            OnslaughtProgressOverrides = [new OnslaughtProgressOverrideRecord { Alliance = "Xenos", Sector = "Iron", Tier = 2 }],
        });

        // Three ordered teams, stored out of insertion order; the second came from a V1 import.
        Team SeedTeam(string name, int position, string? importKey = null) => Team.Create(
            profileId,
            new TeamDraft(name, [TeamMode.WarDefense], ["ultraCalgar", "ultraTitus"], 1, ["ultraDreadnought", "tauBroadside"], null, [],
                "prod notes", MowFlexStartIndex: 1, RarityCap: TeamRarityCap.Legendary),
            position,
            importKey);
        var teams = new[] { SeedTeam("Third team", 3), SeedTeam("First team", 1), SeedTeam("V1 team", 2, "gw ultras") };
        db.Teams.AddRange(teams);

        // An ended war with two attacks and the current war with one, enemy details included.
        var warStartedAt = new DateTimeOffset(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
        var ended = GuildWar.Start(profileId, "guildWarSeasonA", 4, warStartedAt);
        ended.EndedAt = warStartedAt.AddDays(7);
        var current = GuildWar.Start(profileId, "guildWarSeasonB", 5, warStartedAt.AddDays(7));
        current.GameWarId = "guild_war_1";
        current.Sync = new GuildWarSync
        {
            EndsAt = warStartedAt.AddDays(9),
            TokensUsed = 12,
            UnitIds = ["ultraCalgar"],
            SyncedAt = warStartedAt.AddDays(8),
        };
        db.GuildWars.AddRange(ended, current);
        GuildWarAttack SeedAttack(GuildWar war, string zoneId, int minutes, string characterId) => new()
        {
            Id = GuildWarAttackId.From(Guid.CreateVersion7()),
            WarId = war.Id,
            ProfileId = profileId,
            AttackedAt = war.StartedAt.AddMinutes(minutes),
            ZoneId = zoneId,
            Slot = 2,
            RarityCap = GuildWarRarity.Epic,
            Lineup = new GuildWarLineup
            {
                Characters = [new GuildWarLineupUnit
                {
                    UnitId = characterId, Progression = UnitProgression.LegendaryRedThreeStars, Rank = UnitRank.Diamond3, XpLevel = 50,
                    AbilityLevels = [50, 48],
                }],
            },
        };
        // Stored newest first, so the export has to order them.
        db.GuildWarAttacks.AddRange(SeedAttack(ended, "Bastion", 20, "ultraTitus"), SeedAttack(ended, "Armoury", 10, "ultraCalgar"));
        var withEnemy = SeedAttack(current, "Armoury", 5, "ultraCalgar");
        withEnemy.Lineup.Mow = new GuildWarLineupUnit
        {
            UnitId = "ultraDreadnought",
            Progression = UnitProgression.EpicRedOneStar,
            XpLevel = 40,
            AbilityLevels = [40, 40],
        };
        withEnemy.Result = GuildWarAttackResult.Won;
        withEnemy.LostUnitIds = ["ultraDreadnought"];
        withEnemy.Notes = "Slow start.";
        withEnemy.Enemy = new GuildWarEnemy
        {
            Characters = [new GuildWarEnemyUnit { UnitId = "tauAunShi", Rarity = GuildWarRarity.Epic, State = GuildWarEnemyUnitState.Killed }],
        };
        db.GuildWarAttacks.Add(withEnemy);

        await db.SaveChangesAsync(Ct);
        return new SeededSource(
            parent.Id, child.Id, takenAt, [.. teams.Select(team => team.Id)], warStartedAt, [ended.Id, current.Id]);
    }
}
