using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Domain.Projects;

/// <summary>
/// A planning container: the unit goals are grouped, prioritized, and bulk-managed within (plan §3/§5).
/// Every goal must belong to at least one project; each profile has exactly one default project
/// (<see cref="ProjectType.Default"/>, "My Goals"), provisioned on first access, which cannot be archived
/// and is where a goal lands when it would otherwise have no project. There is no "active" project:
/// planning runs over the account-wide goal order.
/// </summary>
public class Project : BaseEntity<ProjectId>, IRevisionedEntity
{
    public long Revision { get; set; }

    public ProfileId ProfileId { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public string? Color { get; set; }

    public ProjectStatus Status { get; set; }

    public ProjectType Type { get; set; }

    /// <summary>How raids for the project's goals are ordered; by default as the account's setting says.</summary>
    public ProjectRaidOrder RaidOrder { get; set; }

    /// <summary>What the project relates to, with <see cref="TargetEventId"/>; both null when it has no target.
    /// The Default project never has one.</summary>
    public ProjectTargetKind? TargetKind { get; set; }

    public string? TargetEventId { get; set; }

    /// <summary>The Legendary Event run the target aims at (1-3), or null for the event's next run. Only set with
    /// a target.</summary>
    public int? TargetRun { get; set; }

    /// <summary>The event points the target aims for by the end of <see cref="TargetRun"/> (the plan wizard's
    /// chosen step), or null when none was chosen. Only set with a target.</summary>
    public int? TargetPoints { get; set; }

    /// <summary>Where the project sits in the profile's project list, ascending (ties by creation time). The
    /// Default project is always listed first whatever its value. A new project goes to the bottom; archiving keeps
    /// the value, so a restored project returns near where it was. Display order only: it never changes goal
    /// priority.</summary>
    public int SortOrder { get; set; }

    public virtual Profile? Profile { get; set; }

    public virtual ICollection<ProjectGoal> ProjectGoals { get; set; } = new List<ProjectGoal>();
}
