using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.Projects;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Projects;

/// <summary>
/// Reorders the caller's project list (spec: <c>project-order</c>). The caller submits every non-archived,
/// non-default project id in the desired order; a set that doesn't match the current one (a project created,
/// archived or restored on another device) is rejected atomically with the current order so the client can
/// review and retry. Display order only: goal priority, membership and every other project field (revision
/// included) are untouched.
/// The default project stays first and is never part of the request.
/// </summary>
public sealed class UpdateProjectOrderEndpoint : Endpoint<UpdateProjectOrderRequest, ProjectOrderResponse>
{
    public const string ProjectOrderSetMismatch = "projectOrderSetMismatch";
    public const string ProjectOrderDuplicate = "projectOrderDuplicate";

    public override void Configure()
    {
        Put("projects/order");
        Summary(summary =>
        {
            summary.Summary = "Reorders the caller's projects.";
            summary.Description = "ProjectIds must be the exact, duplicate-free set of the caller's non-archived "
                + "projects other than the default project, in the desired list order. The default project always "
                + "stays first. Archived projects keep their place, so a restored project returns near where it was. A "
                + "reorder changes no other field of any project, including its revision.";
            summary.Response<ProjectOrderResponse>(StatusCodes.Status200OK, "The new project order.");
            summary.Response(StatusCodes.Status409Conflict,
                "projectOrderSetMismatch or projectOrderDuplicate; current is the order as it stands and nothing changed.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
        });
    }

    public override async Task HandleAsync(UpdateProjectOrderRequest req, CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        // Under the profile lock, so a concurrent create or archive can't slip between the set check and the write.
        await Resolve<ProjectGoalPlanningService>().ExecuteLockedMutationAsync(async transaction =>
        {
            // Scoped to the caller's profile by PlannerDbContext's global query filter.
            var ordered = await db.Projects
                .AsNoTracking()
                .Where(project => project.Status != ProjectStatus.Archived && project.Type != ProjectType.Default)
                .OrderBy(project => project.SortOrder)
                .ThenBy(project => project.CreatedAt)
                .ThenBy(project => project.Id)
                .ToListAsync(ct);

            var requested = req.ProjectIds.Select(ProjectId.From).ToList();
            var rejection = requested.Distinct().Count() != requested.Count
                ? (ProjectOrderDuplicate, "A project appears more than once in the request.")
                : requested.Count != ordered.Count || !requested.ToHashSet().SetEquals(ordered.Select(project => project.Id))
                    ? (ProjectOrderSetMismatch, "The projects do not match the account's current projects.")
                    : ((string Code, string Message)?)null;
            if (rejection is { } problem)
            {
                await this.SendConflictAsync(problem.Code, problem.Message, ToResponse(ordered), ct);
                return;
            }

            await WriteSortOrderAsync(db, profileId, req.ProjectIds, ct);
            await transaction.CommitAsync(ct);
            await Send.OkAsync(new ProjectOrderResponse(req.ProjectIds), ct);
        }, ct);
    }

    /// <summary>Writes sort orders 1..n in <paramref name="orderedIds"/> order, in one statement. Bypasses change
    /// tracking on purpose: list order is not project content, so a reorder changes no other field of any project,
    /// its revision and <c>UpdatedAt</c> included, and an edit loaded before it still saves.</summary>
    private static Task WriteSortOrderAsync(
        PlannerDbContext db, ProfileId profileId, List<Guid> orderedIds, CancellationToken ct)
    {
        if (orderedIds.Count == 0)
            return Task.CompletedTask;
        var ids = orderedIds.ToArray();
        var sortOrders = Enumerable.Range(1, ids.Length).ToArray();
        var profile = profileId.Value;
        return db.Database.ExecuteSqlAsync(
            $"""
            UPDATE projects SET sort_order = v.sort_order
            FROM unnest({ids}, {sortOrders}) AS v(id, sort_order)
            WHERE projects.id = v.id AND projects.profile_id = {profile} AND projects.sort_order <> v.sort_order
            """,
            ct);
    }

    private static ProjectOrderResponse ToResponse(IEnumerable<Project> ordered) =>
        new(ordered.Select(project => project.Id.Value).ToList());
}

/// <param name="ProjectIds">Every non-archived, non-default project id, in the desired list order.</param>
public sealed record UpdateProjectOrderRequest(List<Guid> ProjectIds);

public sealed class UpdateProjectOrderValidator : Validator<UpdateProjectOrderRequest>
{
    public UpdateProjectOrderValidator()
    {
        // No size rule: a list longer than the profile's projects can't match the set check anyway.
        RuleFor(request => request.ProjectIds).NotNull();
    }
}

/// <param name="ProjectIds">The non-archived, non-default project ids in list order (the default project is
/// always listed before them).</param>
public sealed record ProjectOrderResponse(List<Guid> ProjectIds);

public static class ProjectOrderQueries
{
    /// <summary>The <see cref="Project.SortOrder"/> that puts a new project at the bottom of the caller's list:
    /// one past the highest value, archived projects included. Call it under the profile lock.</summary>
    public static async Task<int> NextProjectSortOrderAsync(this PlannerDbContext db, CancellationToken ct) =>
        (await db.Projects.MaxAsync(project => (int?)project.SortOrder, ct) ?? 0) + 1;
}
