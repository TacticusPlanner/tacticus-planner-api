using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.Projects;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Projects;

/// <summary>The bucketed goal figures a project's <see cref="ProjectArchived"/> or <see cref="ProjectDeleted"/>
/// event carries. Read before the change, so a delete still sees its goals.</summary>
internal sealed record ProjectEventStats(bool HasTarget, CountBucket GoalCount, CompletedShare GoalsCompleted, DaysBucket DaysOpen)
{
    public static async Task<ProjectEventStats> ReadAsync(
        PlannerDbContext db, Project project, DateTimeOffset now, CancellationToken ct)
    {
        // Scoped to the caller's profile by PlannerDbContext's global query filter.
        var statuses = await db.Goals
            .Where(goal => db.ProjectGoals.Any(entry => entry.ProjectId == project.Id && entry.GoalId == goal.Id))
            .Select(goal => goal.Status)
            .ToListAsync(ct);
        var completed = statuses.Count(status => status == GoalStatus.Completed);
        return new ProjectEventStats(
            project.TargetKind is not null,
            ProductEventBuckets.Count(statuses.Count),
            ProductEventBuckets.Share(completed, statuses.Count),
            ProductEventBuckets.Days(project.CreatedAt, now));
    }

    public ProjectArchived Archived() => new(HasTarget, GoalCount, GoalsCompleted, DaysOpen);

    public ProjectDeleted Deleted(bool hasDeletedGoals) => new(HasTarget, GoalCount, GoalsCompleted, DaysOpen, hasDeletedGoals);
}
