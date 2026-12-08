using System.Text.Json.Serialization;
using TacticusPlanner.Domain.LegendaryEvents;
using TacticusPlanner.Domain.Projects;
using TacticusPlanner.GameCatalog;

namespace TacticusPlanner.Api.Features.Projects;

/// <summary>A project's optional target on the wire: <c>{ kind, eventId, run, points }</c>, where <c>kind</c> is
/// <c>legendaryEvent</c>, <c>eventId</c> a served <c>lres</c> id, <c>run</c> the run it aims at (1-3, or null for
/// the event's next run) and <c>points</c> the event points it aims for by that run's end (or null) (spec:
/// project-event-target). <c>run</c> and <c>points</c> are always written in a response; a request may leave them
/// out (they read as null).</summary>
public sealed record ProjectTargetDto(
    [property: JsonRequired] ProjectTargetKind Kind,
    string EventId,
    int? Run,
    int? Points);

/// <summary>
/// Validates and applies project targets against the current Game Catalog. Events are catalog records, not
/// rows, so the id is checked at write time only; a target whose event a later catalog drops still reads.
/// </summary>
public sealed class ProjectTargets(IGameCatalogProvider catalog)
{
    /// <summary>The field and message of the first problem with <paramref name="target"/>, or null when it can be
    /// stored on a project of <paramref name="type"/>. A null target is always valid, and so is resending the
    /// <paramref name="stored"/> one: renaming or archiving a project whose event the catalog dropped still saves.</summary>
    public (string Field, string Message)? Validate(
        ProjectTargetDto? target, ProjectType type, ProjectTargetDto? stored = null)
    {
        if (target is null || target == stored)
        {
            return null;
        }

        if (type == ProjectType.Default)
        {
            return ("target", "The default project cannot have a target.");
        }

        if (target.Run is { } run && run is < LegendaryEventValidation.MinRun or > LegendaryEventValidation.MaxRun)
        {
            return ("target.run", $"target.run must be between {LegendaryEventValidation.MinRun} and {LegendaryEventValidation.MaxRun}.");
        }

        if (target.Points is { } points && points is < 0 or > ProjectValidation.MaxTargetPoints)
        {
            return ("target.points", $"target.points must be between 0 and {ProjectValidation.MaxTargetPoints}.");
        }

        return catalog.Current.LreViews.Any(view => view.Id == target.EventId)
            ? null
            : ("target.eventId", "target.eventId must be a Legendary Event id.");
    }

    public static void Apply(Project project, ProjectTargetDto? target)
    {
        project.TargetKind = target?.Kind;
        project.TargetEventId = target?.EventId;
        project.TargetRun = target?.Run;
        project.TargetPoints = target?.Points;
    }

    public static ProjectTargetDto? ToDto(Project project) =>
        project is { TargetKind: ProjectTargetKind.LegendaryEvent, TargetEventId: { } eventId }
            ? new ProjectTargetDto(ProjectTargetKind.LegendaryEvent, eventId, project.TargetRun, project.TargetPoints)
            : null;
}
