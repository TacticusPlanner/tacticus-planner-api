using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Goals;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.PlayerData.Chunks;
using TacticusPlanner.GameDomain;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>
/// A create request built from an older roster than the synced one (`goal-creation`): its start is raised to
/// the unit's current level, and only a target the unit has already reached is rejected.
/// </summary>
public sealed class CreateGoalStaleStartTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string CharacterId = "blackTerminator";

    [Fact]
    public async Task RankStartBelowTheCurrentRankIsRaisedToIt()
    {
        var client = await ProvisionAsync();

        var created = await client.CreateGoalAsync(Goal(GoalType.Rank, new CreateGoalConfigRequest(
            Rank: new RankTargetRequest((int)UnitRank.Gold1 - 1, true, 2, (int)UnitRank.Gold1 + 2, false, 0))));

        Assert.Equal((int)UnitRank.Gold1, created.Config.Rank!.Start);
        Assert.False(created.Config.Rank.StartPointFive);
        Assert.Equal(0, created.Config.Rank.StartAppliedUpgrades);
        Assert.Equal((int)UnitRank.Gold1 + 2, created.Config.Rank.End);
    }

    [Fact]
    public async Task AscensionStartBelowTheCurrentProgressionIsRaisedToIt()
    {
        var client = await ProvisionAsync();

        var created = await client.CreateGoalAsync(Goal(GoalType.Ascension, new CreateGoalConfigRequest(
            Progression: new ProgressionTargetRequest(
                UnitProgression.EpicRedOneStar, UnitProgression.LegendaryRedThreeStars))));

        Assert.Equal(UnitProgression.EpicRedTwoStars, created.Config.Progression!.Start);
        Assert.Equal(UnitProgression.LegendaryRedThreeStars, created.Config.Progression.End);
    }

    [Fact]
    public async Task AbilityStartsBelowTheCurrentLevelsAreRaisedToThem()
    {
        var client = await ProvisionAsync();

        // The passive track is left alone at its old level, so it must not end below its raised start.
        var created = await client.CreateGoalAsync(Goal(GoalType.Ability, new CreateGoalConfigRequest(
            Ability: new AbilityTargetRequest(29, 35, 24, 24))));

        Assert.Equal(new AbilityTargetResponse(30, 35, 25, 25), created.Config.Ability);
    }

    [Theory]
    [InlineData(GoalType.Rank)]
    [InlineData(GoalType.Ascension)]
    [InlineData(GoalType.Ability)]
    public async Task ATargetTheUnitHasAlreadyReachedIsRejected(GoalType goalType)
    {
        var client = await ProvisionAsync();

        var response = await client.PostGoalAsync(Goal(goalType, goalType switch
        {
            GoalType.Rank => new CreateGoalConfigRequest(Rank: new RankTargetRequest(
                (int)UnitRank.Gold1 - 1, false, 0, (int)UnitRank.Gold1, false, 0)),
            GoalType.Ascension => new CreateGoalConfigRequest(Progression: new ProgressionTargetRequest(
                UnitProgression.EpicRedOneStar, UnitProgression.EpicRedTwoStars)),
            _ => new CreateGoalConfigRequest(Ability: new AbilityTargetRequest(29, 30, 24, 25)),
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "above",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARaisedStartReplacesTheOldSnapshot()
    {
        var client = await ProvisionAsync();
        var snapshot = new CreateGoalSnapshotRequest(
            UnitRank.Silver3, UnitProgression.EpicRedOneStar, 29, 24, [new("upgHpC001", 3)], [new("upgHpC001", 1)]);

        var raised = await client.CreateGoalAsync(Goal(GoalType.Ability, new CreateGoalConfigRequest(
            Ability: new AbilityTargetRequest(29, 35, 24, 24))) with
        { Snapshot = snapshot });

        Assert.Equal(UnitRank.Gold1, raised.Snapshot!.InitialRank);
        Assert.Equal(UnitProgression.EpicRedTwoStars, raised.Snapshot.InitialProgression);
        Assert.Equal(30, raised.Snapshot.InitialActiveAbilityLevel);
        Assert.Equal(25, raised.Snapshot.InitialPassiveAbilityLevel);
        Assert.Empty(raised.Snapshot.InitialRequirement);
        Assert.Empty(raised.Snapshot.InitialInventoryContribution);

        // A start the roster agrees with keeps the snapshot it was sent with.
        var current = await client.CreateGoalAsync(Goal(GoalType.Ability, new CreateGoalConfigRequest(
            Ability: new AbilityTargetRequest(30, 34, 25, 25))) with
        { Snapshot = snapshot });

        Assert.Equal(new GoalSnapshotResourceResponse("upgHpC001", 3), Assert.Single(current.Snapshot!.InitialRequirement));
    }

    [Fact]
    public async Task AbilityMilestonesTheUnitHasPassedOnOneTrackAreRejected()
    {
        var client = await ProvisionAsync();

        // Active is at 30 already, so both steps are left with only passive 25 to 28.
        var response = await client.PostGoalAsync(new CreateCombinedGoalsRequest(
            GoalEntityType.Character,
            CharacterId,
            null,
            [
                new CombinedGoalSpec(GoalType.Ability, new CreateGoalConfigRequest(
                    Ability: new AbilityTargetRequest(27, 28, 24, 28)), []),
                new CombinedGoalSpec(GoalType.Ability, new CreateGoalConfigRequest(
                    Ability: new AbilityTargetRequest(27, 30, 24, 28)), [0]),
            ]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "same target",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.Ordinal);
    }

    private static CreateGoalRequest Goal(GoalType goalType, CreateGoalConfigRequest config) =>
        new(GoalEntityType.Character, CharacterId, goalType, config, null);

    /// <summary>The synced unit is Gold1, Epic with two red stars, abilities 30/25.</summary>
    private async Task<HttpClient> ProvisionAsync()
    {
        var subject = $"stale-start-{Guid.NewGuid()}";
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory, subject);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var profileId = (await db.Profiles.IgnoreQueryFilters()
            .FirstAsync(entity => entity.Subject == subject, TestContext.Current.CancellationToken)).Id;
        db.PlayerDataSnapshots.Add(new PlayerDataSnapshot
        {
            Id = profileId,
            Characters =
            [
                new PlayerCharacterRecord
                {
                    UnitId = UnitId.From(CharacterId),
                    Rank = UnitRank.Gold1,
                    ProgressionIndex = UnitProgression.EpicRedTwoStars,
                    Abilities =
                    [
                        new PlayerUnitAbilityRecord { AbilityId = "active", Level = 30 },
                        new PlayerUnitAbilityRecord { AbilityId = "passive", Level = 25 },
                    ],
                },
            ],
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return client;
    }
}
