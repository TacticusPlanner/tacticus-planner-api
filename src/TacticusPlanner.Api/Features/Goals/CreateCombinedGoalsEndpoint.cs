using System.Text.Json.Serialization;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.Projects;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.Projects;
using TacticusPlanner.GameDomain;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Goals;

/// <summary>
/// Creates one goal, or several linked goals for one entity, in a single call (the only creation route). For the
/// combined flow the client composes any combination of Unlock/Ascension/Rank/Ability/Upgrade targets, detects
/// unmet prerequisites (it holds the live player data) and orders the request accordingly; this endpoint persists
/// the whole set atomically, each spec's <see cref="CombinedGoalSpec.DependsOnIndex"/> resolved into real
/// <see cref="Goal.DependsOn"/> edges, plus any <see cref="CombinedGoalSpec.DependsOnGoalIds"/> naming the unit's
/// existing in-flight goals. A goal type may repeat (a milestone ladder) as long as the end targets differ
/// (<c>goal-target-milestones</c>). Every goal lands in the given projects, or the caller's default project.
/// </summary>
public sealed class CreateCombinedGoalsEndpoint
    : Endpoint<CreateCombinedGoalsRequest, CreateCombinedGoalsResponse, GoalMapper>
{
    public override void Configure()
    {
        Post("goals");
        Summary(summary =>
        {
            summary.Summary = "Creates one goal, or several linked goals for one entity, in one call.";
            summary.Description = "A single goal is a one-spec request. Each spec's DependsOnIndex (indices into "
                + "this same request's Goals list, referencing only earlier entries) is resolved into real DependsOn "
                + "edges; DependsOnGoalIds adds edges to the same unit's existing Active/Paused goals, and an existing "
                + "Ascension goal reachable through them lifts the rarity cap the targets are validated against. A goal "
                + "type may appear more than once when the end targets differ. Assigns the whole set to the given project(s), or the caller's default project (created on "
                + "first use) when none is given. Each spec may carry notes. position (request-level, 1 to in-flight count + 1) inserts the set there in request order, shifting later goals down; null appends at the end. Every goal starts Active; startPaused (request-level boolean, "
                + "default false) creates the whole set Paused instead and cannot be set per goal. A start below the unit's current synced level is raised to it.";
            summary.Response<CreateCombinedGoalsResponse>(StatusCodes.Status200OK, "The newly created goals, in request order.");
            summary.Response(StatusCodes.Status400BadRequest,
                "Invalid entity/goal type, a bad DependsOnIndex or DependsOnGoalIds, an unknown project, a null/per-goal startPaused, notes over the limit, a position out of range, or "
                + "goalLimitReached: the set would put more than 200 non-archived goals of one type on the profile.");
            summary.Response(StatusCodes.Status409Conflict,
                "slotOccupied: an active or paused goal already holds one of the requested slots (current: that goal).");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
        });
    }

    public override async Task HandleAsync(CreateCombinedGoalsRequest req, CancellationToken ct)
    {
        var state = ProcessorState<CurrentUserState>();
        if (state.ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        var projects = Resolve<ProjectsService>();
        var targetValidation = Resolve<GoalTargetValidationService>();
        var entityType = req.EntityType;

        // One roster read for every spec in the request.
        var units = await targetValidation.LoadUnitsAsync(profileId, req.EntityId.Trim(), ct);
        // What gets validated and stored: each spec with a start older than the roster raised to it.
        var specs = req.Goals
            .Select(spec => GoalTargetValidationService.RaiseStarts(spec, units))
            .ToList();
        var parsedGoalTypes = new List<GoalType>(req.Goals.Count);
        // Each spec's transitive dependency closure, computed in one forward pass — DependsOnIndex is
        // guaranteed (by CreateCombinedGoalsValidator) to reference only strictly earlier indices, so
        // closures[d] for every d in a spec's direct deps is already complete by the time we reach it.
        var closures = new List<HashSet<int>>(req.Goals.Count);
        // Floors of the specs that depend (directly or through an earlier spec) on existing goals: their caps
        // can only be checked once those goals are read under the profile lock.
        var deferredFloors = new Dictionary<int, UnitProgression?>();
        for (var i = 0; i < req.Goals.Count; i++)
        {
            var spec = req.Goals[i];
            var goalType = spec.GoalType;
            parsedGoalTypes.Add(goalType);

            var directDeps = spec.DependsOnIndex ?? [];
            var closure = new HashSet<int>(directDeps);
            foreach (var dependencyIndex in directDeps)
                closure.UnionWith(closures[dependencyIndex]);
            closures.Add(closure);

            if (targetValidation.ValidateSnapshotResources(spec.Snapshot) is { } snapshotError)
            {
                AddError(request => request.Goals, snapshotError);
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }

            // The lift is gated on a declared dependency (goal-target-model): only Ascension specs within
            // this spec's own closure count, not every Ascension spec anywhere in the request.
            var ascensionEndIndices = closure
                .Where(dependencyIndex => parsedGoalTypes[dependencyIndex] == GoalType.Ascension)
                .Select(dependencyIndex => req.Goals[dependencyIndex].Config.Progression)
                .OfType<ProgressionTargetRequest>()
                .Select(progression => (int)progression.End)
                .ToList();
            UnitProgression? effectiveProgressionFloor =
                ascensionEndIndices.Count > 0 ? (UnitProgression)ascensionEndIndices.Max() : null;

            if (closure.Append(i).Any(index => req.Goals[index].DependsOnGoalIds is { Count: > 0 }))
            {
                deferredFloors[i] = effectiveProgressionFloor;
                continue;
            }

            if (targetValidation.Validate(
                units, entityType, req.EntityId.Trim(), goalType, specs[i].Config, effectiveProgressionFloor)
                is { } targetError)
            {
                AddError(targetError);
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }
        }

        if (RaisedToOneTarget(req.Goals, specs))
        {
            AddError(request => request.Goals,
                "The unit's synced levels are above the starts in this request, which leaves two of its goals with the same target.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        List<Project> targetProjects;
        if (req.Projects is { Count: > 0 } requestedProjects)
        {
            var distinctIds = requestedProjects.Select(entry => entry.ProjectId).Distinct().Select(ProjectId.From).ToList();
            var found = await db.Projects
                .Where(entity => distinctIds.Contains(entity.Id))
                .ToListAsync(ct);
            if (found.Count != distinctIds.Count)
            {
                AddError(request => request.Projects, "Unknown project.");
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }

            targetProjects = found;
        }
        else
        {
            targetProjects = [await projects.EnsureDefaultProjectAsync(profileId, ct)];
        }

        // Request-wide, not per spec: the set is one dependency chain, so a Paused prerequisite under an
        // Active dependent is a state nothing needs.
        var status = req.StartPaused ? GoalStatus.Paused : GoalStatus.Active;

        // DependsOn references another spec's GoalId, only resolvable once every goal in the set has one.
        // CreateCombinedGoalsValidator guarantees strictly-earlier indices; re-checked here rather than trusting an
        // invariant enforced elsewhere.
        var goals = req.Goals.Select((spec, i) => new Goal(entityType, req.EntityId.Trim(), parsedGoalTypes[i])
        {
            Id = GoalId.From(Guid.CreateVersion7()),
            ProfileId = profileId,
            Status = status,
            Config = GoalMapper.MapConfig(specs[i].Config),
            Snapshot = GoalMapper.MapSnapshot(specs[i].Snapshot),
            Notes = spec.Notes,
            LinkedGoalIds = spec.LinkedGoalIds ?? [],
        }).ToList();
        for (var i = 0; i < req.Goals.Count; i++)
        {
            var indices = req.Goals[i].DependsOnIndex ?? [];
            if (indices.Any(index => index < 0 || index >= i))
            {
                AddError(request => request.Goals, "DependsOnIndex must reference an earlier goal in this request.");
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }

            goals[i].DependsOn = indices.Select(index => goals[index].Id.Value)
                .Concat(req.Goals[i].DependsOnGoalIds ?? [])
                .Distinct()
                .ToList();
        }

        var now = Resolve<TimeProvider>().GetUtcNow();
        var planning = Resolve<ProjectGoalPlanningService>();
        await planning.ExecuteLockedMutationAsync(async transaction =>
        {
            var order = Resolve<GoalOrderService>();
            if (deferredFloors.Count > 0)
            {
                var inFlight = (await order.InFlightAsync(ct)).ToDictionary(goal => goal.Id.Value);
                var existingIds = req.Goals.SelectMany(spec => spec.DependsOnGoalIds ?? []).Distinct().ToList();
                if (existingIds.Any(id => !inFlight.TryGetValue(id, out var existing)
                    || existing.EntityType != entityType
                    || existing.EntityId != req.EntityId.Trim()))
                {
                    AddError(request => request.Goals,
                        "DependsOnGoalIds must reference active or paused goals of the same unit.");
                    await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                    return;
                }

                var unitGoals = await AscensionFloor.LoadUnitGoalsAsync(db, entityType, req.EntityId.Trim(), ct);
                foreach (var (i, inRequestFloor) in deferredFloors.OrderBy(entry => entry.Key))
                {
                    var roots = closures[i].Append(i).SelectMany(index => req.Goals[index].DependsOnGoalIds ?? []);
                    var floor = AscensionFloor.Max(inRequestFloor, AscensionFloor.Reachable(roots, unitGoals));
                    if (targetValidation.Validate(
                        units, entityType, req.EntityId.Trim(), parsedGoalTypes[i], specs[i].Config, floor)
                        is { } targetError)
                    {
                        AddError(targetError);
                        await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                        return;
                    }
                }
            }

            if (goals.Any(goal => goal.LinkedGoalIds.Count > 0))
            {
                var inFlight = (await order.InFlightAsync(ct)).ToDictionary(goal => goal.Id.Value);
                if (goals.Select(goal => GoalLinkRules.Error(
                        goal.GoalType, goal.EntityType, goal.EntityId, goal.LinkedGoalIds, inFlight))
                    .FirstOrDefault(error => error is not null) is { } linkError)
                {
                    AddError(request => request.Goals, linkError);
                    await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                    return;
                }
            }

            // The upper bound needs the in-flight count, only consistent under the profile lock.
            if (req.Position is { } position && (position < 1 || position > (await order.InFlightAsync(ct)).Count + 1))
            {
                AddError(request => request.Position!, "The position must be between 1 and the number of in-flight goals + 1.");
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }

            // At most one Active/Paused goal per slot of the profile (per GoalTargetKey; Unlock: per unit).
            if (await planning.FindConflictAsync(goals, ct) is { } existingConflict)
            {
                await GoalProblems.SendSlotConflictAsync(this, existingConflict, ct);
                return;
            }

            var (fullType, existingGoalCount) = await planning.CheckGoalLimitAsync(goals, ct);
            if (fullType is not null)
            {
                AddError(GoalProblems.GoalLimitFailure("goals", fullType.Value));
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }

            // The account's first goal: it held no active, paused or completed goal before this request.
            var isFirstGoal = existingGoalCount == 0;
            db.Goals.AddRange(goals);
            // Once each, in request order, however many projects they are filed into.
            foreach (var goal in goals)
                await order.AppendAsync(goal, ct);
            if (req.Position is { } insertAt)
                await order.MoveAppendedToAsync(insertAt, ct);
            foreach (var project in targetProjects)
                db.ProjectGoals.AddRange(goals.Select(goal => ProjectGoalPlanningService.CreateMembership(project.Id, goal.Id, now)));

            await order.CompleteAsync(ct);
            await transaction.CommitAsync(ct);

            Resolve<ProductEventReporter>().Report(profileId, goals.Select((goal, i) => new GoalCreated(
                goal.GoalType, goal.EntityType, IsFirst: isFirstGoal && i == 0, IsInSet: goals.Count > 1,
                IsPaused: goal.Status == GoalStatus.Paused)));

            var projectIds = targetProjects.Select(project => project.Id.Value).ToList();
            await Send.OkAsync(
                new CreateCombinedGoalsResponse(goals.Select(goal => Map.ToDetail(goal, projectIds)).ToList()), ct);
        }, ct);
    }

    /// <summary>Whether raising the starts gave two goals of the request one target key that they didn't share as
    /// sent: two Ability milestones that differ only on a track the unit has since passed. The slot check would
    /// report it as a conflict with a goal that was never saved.</summary>
    private static bool RaisedToOneTarget(List<CombinedGoalSpec> sent, List<CombinedGoalSpec> raised)
    {
        var sentKeys = sent.Select(TargetKey).ToList();
        var raisedKeys = raised.Select(TargetKey).ToList();
        return raisedKeys.Where((key, i) => Enumerable.Range(0, i)
            .Any(earlier => raisedKeys[earlier] == key && sentKeys[earlier] != sentKeys[i])).Any();

        static (GoalType, string?) TargetKey(CombinedGoalSpec spec) =>
            (spec.GoalType, GoalTargetKey.For(spec.GoalType, GoalMapper.MapConfig(spec.Config)));
    }
}

public sealed record CreateCombinedGoalsRequest(
    [property: JsonRequired] GoalEntityType EntityType,
    string EntityId,
    List<ProjectPriorityRequest>? Projects,
    List<CombinedGoalSpec> Goals,
    // Non-nullable: an explicit null fails binding with a 400 naming startPaused.
    bool StartPaused = false,
    // 1-based position in the account-wide order for the first goal (the rest follow in request order);
    // null appends at the end.
    int? Position = null
);

/// <summary>One goal within a creation request. Unknown members (notably a per-goal <c>startPaused</c>) are
/// rejected, not ignored. <see cref="DependsOnIndex"/> holds indices into
/// the parent request's <see cref="CreateCombinedGoalsRequest.Goals"/> list — each must reference a
/// strictly earlier position (validated by <see cref="CreateCombinedGoalsValidator"/>), resolved into real
/// <see cref="Goal.DependsOn"/> ids by the endpoint. <see cref="DependsOnGoalIds"/> names existing Active/Paused
/// goals of the same unit (checked under the profile lock) and is merged into the same edges.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CombinedGoalSpec(
    [property: JsonRequired] GoalType GoalType,
    CreateGoalConfigRequest Config,
    List<int> DependsOnIndex,
    CreateGoalSnapshotRequest? Snapshot = null,
    List<Guid>? DependsOnGoalIds = null,
    string? Notes = null,
    // Upgrade goals only: existing Active/Paused Rank (Character) or Ability (Mow) goals of the same unit this
    // goal pre-farms for (see Goal.LinkedGoalIds).
    List<Guid>? LinkedGoalIds = null
);

public sealed record CreateCombinedGoalsResponse(List<GoalDetailResponse> Goals);

/// <summary>One target project a newly created goal is filed into. A goal takes no caller-chosen
/// priority: it appends once to the account-wide in-flight order however many projects it joins.</summary>
public sealed record ProjectPriorityRequest(Guid ProjectId);

public sealed record CreateGoalConfigRequest(
    RankTargetRequest? Rank = null,
    ProgressionTargetRequest? Progression = null,
    AbilityTargetRequest? Ability = null,
    List<CampaignBattleId>? FarmingLocationIds = null,
    FarmingStrategy? FarmingStrategy = null,
    List<AcquisitionSourceRequest>? AcquisitionSources = null,
    UpgradeTargetRequest? Upgrade = null,
    bool ManualXp = false
);

/// <summary>One selected shard acquisition source (plan: multi-select Campaigns/Onslaught/Shops picker).
/// <see cref="Kind"/> must be one of <see cref="Domain.Goals.AcquisitionSourceKinds"/>; <see cref="Ids"/>
/// carries campaign battle ids for <c>Campaign</c>, shop-offer ids
/// (<c>&lt;shopId&gt;:&lt;rewardType&gt;</c>) for <c>Shop</c>, and must be empty for <c>Onslaught</c>.
/// Kept as plain strings (not <see cref="CampaignBattleId"/>) because the id type varies by kind; the
/// campaign ids are validated against the character's shard nodes in
/// <see cref="GoalTargetValidationService"/>.</summary>
public sealed record AcquisitionSourceRequest([property: JsonRequired] AcquisitionSourceKind Kind, List<string> Ids);

public sealed record RankTargetRequest(
    int Start,
    bool StartPointFive,
    int StartAppliedUpgrades,
    int End,
    bool EndPointFive,
    int EndAppliedUpgrades
);

public sealed record ProgressionTargetRequest(
    [property: JsonRequired] UnitProgression Start,
    [property: JsonRequired] UnitProgression End);

public sealed record AbilityTargetRequest(int ActiveStart, int ActiveEnd, int PassiveStart, int PassiveEnd);

/// <summary>Optional progression ranges the goal was created against: <c>RankRange</c> (Character only) is a
/// rank-ladder index pair (<c>UnitRank</c> ordinal, e.g. Stone2 = 1); <c>ActiveRange</c>/<c>PassiveRange</c>
/// (Mow only) are ability-level pairs. Omitted groups stay null — no overlap de-duplication.</summary>
public sealed record UpgradeTargetRequest(
    List<UpgradeMaterialTargetRequest> Targets,
    UpgradeRangeRequest? RankRange = null,
    UpgradeRangeRequest? ActiveRange = null,
    UpgradeRangeRequest? PassiveRange = null
);

/// <summary>Nullable members so a half-present group is detectable (and rejected with a 400) rather than
/// silently defaulting to 0.</summary>
public sealed record UpgradeRangeRequest(int? Start, int? End);

public sealed record UpgradeMaterialTargetRequest(string UpgradeId, int Quantity);

public sealed record CreateGoalSnapshotRequest(
    UnitRank? InitialRank = null,
    UnitProgression? InitialProgression = null,
    int? InitialActiveAbilityLevel = null,
    int? InitialPassiveAbilityLevel = null,
    List<GoalSnapshotResourceRequest>? InitialRequirement = null,
    List<GoalSnapshotResourceRequest>? InitialInventoryContribution = null
);

public sealed record GoalSnapshotResourceRequest(string ResourceId, int Count);
