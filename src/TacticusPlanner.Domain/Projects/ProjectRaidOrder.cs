namespace TacticusPlanner.Domain.Projects;

/// <summary>How the raids for a project's goals are ordered. Persisted as a string. The clients plan with it; the
/// API only stores it.</summary>
public enum ProjectRaidOrder
{
    /// <summary>The account's raid order.</summary>
    Account = 0,

    /// <summary>The project's goals one by one, in global priority order.</summary>
    ByPriority = 1,

    /// <summary>The project's goals share one list of materials.</summary>
    Combined = 2,
}
