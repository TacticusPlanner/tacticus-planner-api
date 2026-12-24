using System.Text;
using TacticusPlanner.Domain.Goals;

namespace TacticusPlanner.Api.Features.Analytics;

/// <summary>
/// A product event with properties, reported through <see cref="IProductAnalytics.Report"/>. Closed: every event is
/// a sealed record below, and each takes only enums and booleans, so no call site can attach an id, a name, a count
/// or any other free value (specs/product-analytics-events/spec.md's privacy floor). Quantities from a player's own
/// data are buckets (<see cref="CountBucket"/>, <see cref="DaysBucket"/>), never exact values.
/// </summary>
public abstract record ProductEvent
{
    private protected ProductEvent()
    {
    }

    /// <summary>The event name: <c>&lt;area&gt;_&lt;object&gt;_&lt;past-tense verb&gt;</c>, lowercase snake_case.</summary>
    public abstract string EventName { get; }

    /// <summary>The event's properties with snake_case keys and string or boolean values.</summary>
    public abstract IReadOnlyDictionary<string, object> ToProperties();

    private protected static string Snake(Enum value)
    {
        var name = value.ToString();
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
                builder.Append('_');
            builder.Append(char.ToLowerInvariant(name[i]));
        }

        return builder.ToString();
    }
}

/// <summary>The setup step that finished account setup (a Tacticus key and a chosen name).</summary>
public enum SetupStep
{
    Name,
    TacticusKey,
}

/// <summary>Where a Tacticus key or a first player-data sync came from.</summary>
public enum ConnectionSource
{
    /// <summary>The account settings or setup key step (<c>PUT account/tacticus-integration</c>).</summary>
    Settings,

    /// <summary>The V1 import, which can bring a key and runs a first sync.</summary>
    V1Import,

    /// <summary>A direct sync (<c>POST player-data/sync</c>).</summary>
    Sync,
}

/// <summary>Whether a goal's target was reached when it was deleted. The server doesn't compute attainment, so this
/// is the client's answer.</summary>
public enum GoalAttainment
{
    /// <summary>The client didn't say, or couldn't tell (player data not loaded or synced, an archived goal).</summary>
    Unknown,
    Reached,
    NotReached,
}

/// <summary>The control a goal was deleted from.</summary>
public enum GoalDeleteSource
{
    /// <summary>The client didn't say.</summary>
    Unknown,

    /// <summary>The goal's own row or card menu.</summary>
    RowMenu,

    /// <summary>The Delete button a reached goal's card shows.</summary>
    ReachedCard,

    /// <summary>The bulk delete of selected goals; one event per goal.</summary>
    Bulk,
}

public enum ConnectionOutcome
{
    Ok,

    /// <summary>The key was not saved; <see cref="KeyRejectionReason"/> says why.</summary>
    Rejected,
}

/// <summary>Why a submitted Tacticus key was not saved.</summary>
public enum KeyRejectionReason
{
    /// <summary>The key was saved. Not reported.</summary>
    None,

    /// <summary>The key could not be validated and is not a GUID, the format of every Tacticus key.</summary>
    Malformed,

    /// <summary>Tacticus does not know the key (never valid, revoked or replaced), or returned no player for it.</summary>
    Refused,

    /// <summary>Tacticus knows the key, but it lacks the Player scope.</summary>
    MissingScope,

    /// <summary>The key was submitted with a Tacticus user id another profile already uses, so neither was saved.</summary>
    InUse,

    /// <summary>Tacticus failed or timed out, so the key could not be checked.</summary>
    UpstreamUnavailable,
}

public enum SyncOutcome
{
    Ok,

    /// <summary>Tacticus refused the stored key (revoked, replaced or missing the Player scope).</summary>
    KeyRefused,

    /// <summary>Tacticus rejected the request for another reason (400 or 404).</summary>
    UpstreamRejected,

    /// <summary>Tacticus failed or timed out.</summary>
    UpstreamUnavailable,
}

/// <summary>A count of goals, bucketed.</summary>
public enum CountBucket
{
    None,
    One,
    TwoToFive,
    SixToTwenty,
    OverTwenty,
}

/// <summary>How long something existed before it ended, bucketed.</summary>
public enum DaysBucket
{
    UnderOne,
    OneToSix,
    SevenToTwentyNine,
    ThirtyToEightyNine,
    NinetyPlus,
}

/// <summary>How many of a project's goals were completed.</summary>
public enum CompletedShare
{
    None,
    Some,
    All,
}

public static class ProductEventBuckets
{
    public static CountBucket Count(int count) => count switch
    {
        <= 0 => CountBucket.None,
        1 => CountBucket.One,
        <= 5 => CountBucket.TwoToFive,
        <= 20 => CountBucket.SixToTwenty,
        _ => CountBucket.OverTwenty,
    };

    public static DaysBucket Days(DateTimeOffset start, DateTimeOffset end) => (end - start).TotalDays switch
    {
        < 1 => DaysBucket.UnderOne,
        < 7 => DaysBucket.OneToSix,
        < 30 => DaysBucket.SevenToTwentyNine,
        < 90 => DaysBucket.ThirtyToEightyNine,
        _ => DaysBucket.NinetyPlus,
    };

    public static CompletedShare Share(int completed, int total) =>
        completed <= 0 || total <= 0 ? CompletedShare.None
        : completed >= total ? CompletedShare.All
        : CompletedShare.Some;
}

/// <summary>Account setup finished: the account now has both a Tacticus key and a chosen name. Once per account.</summary>
public sealed record AccountSetupCompleted(SetupStep LastStep) : ProductEvent
{
    public override string EventName => "account_setup_completed";

    public override IReadOnlyDictionary<string, object> ToProperties() =>
        new Dictionary<string, object> { ["last_step"] = Snake(LastStep) };
}

/// <summary>A new Tacticus key was submitted. <see cref="IsFirst"/> when the account had no key before;
/// <see cref="Reason"/> is reported only for a rejected key.</summary>
public sealed record TacticusAccountConnected(
    ConnectionSource Source,
    ConnectionOutcome Outcome,
    bool IsFirst,
    KeyRejectionReason Reason = KeyRejectionReason.None)
    : ProductEvent
{
    public override string EventName => "tacticus_account_connected";

    public override IReadOnlyDictionary<string, object> ToProperties()
    {
        var properties = new Dictionary<string, object>
        {
            ["source"] = Snake(Source),
            ["outcome"] = Snake(Outcome),
            ["is_first"] = IsFirst,
        };
        if (Reason != KeyRejectionReason.None)
            properties["reason"] = Snake(Reason);

        return properties;
    }
}

/// <summary>The account's first successful player-data sync, or any failed one.</summary>
public sealed record PlayerDataSynced(ConnectionSource Source, SyncOutcome Outcome, bool IsFirst) : ProductEvent
{
    public override string EventName => "player_data_synced";

    public override IReadOnlyDictionary<string, object> ToProperties() => new Dictionary<string, object>
    {
        ["source"] = Snake(Source),
        ["outcome"] = Snake(Outcome),
        ["is_first"] = IsFirst,
    };
}

/// <summary>One goal was created. <see cref="IsFirst"/> when the account held no active, paused or completed goal
/// before; <see cref="IsInSet"/>
/// when it was created with linked goals for the same unit.</summary>
public sealed record GoalCreated(GoalType GoalType, GoalEntityType EntityType, bool IsFirst, bool IsInSet, bool IsPaused)
    : ProductEvent
{
    public override string EventName => "goal_created";

    public override IReadOnlyDictionary<string, object> ToProperties() => new Dictionary<string, object>
    {
        ["goal_type"] = Snake(GoalType),
        ["entity_type"] = Snake(EntityType),
        ["is_first"] = IsFirst,
        ["is_in_set"] = IsInSet,
        ["is_paused"] = IsPaused,
    };
}

/// <summary>A goal was marked completed.</summary>
public sealed record GoalCompleted(GoalType GoalType, GoalEntityType EntityType, DaysBucket DaysOpen) : ProductEvent
{
    public override string EventName => "goal_completed";

    public override IReadOnlyDictionary<string, object> ToProperties() => GoalEnded(GoalType, EntityType, DaysOpen);

    internal static Dictionary<string, object> GoalEnded(GoalType goalType, GoalEntityType entityType, DaysBucket daysOpen) => new()
    {
        ["goal_type"] = Snake(goalType),
        ["entity_type"] = Snake(entityType),
        ["days_open"] = Snake(daysOpen),
    };
}

/// <summary>A goal was archived without being completed.</summary>
public sealed record GoalArchived(GoalType GoalType, GoalEntityType EntityType, DaysBucket DaysOpen) : ProductEvent
{
    public override string EventName => "goal_archived";

    public override IReadOnlyDictionary<string, object> ToProperties() =>
        GoalCompleted.GoalEnded(GoalType, EntityType, DaysOpen);
}

/// <summary>A goal was deleted on its own (not as part of deleting its project). <see cref="Status"/> is the status
/// it had. <see cref="Attainment"/> and <see cref="Source"/> are what the client said, so a reached goal that was
/// cleared can be told from an abandoned one, and a single delete from a bulk one.</summary>
public sealed record GoalDeleted(
    GoalType GoalType, GoalEntityType EntityType, GoalStatus Status, DaysBucket DaysOpen,
    GoalAttainment Attainment, GoalDeleteSource Source)
    : ProductEvent
{
    public override string EventName => "goal_deleted";

    public override IReadOnlyDictionary<string, object> ToProperties()
    {
        var properties = GoalCompleted.GoalEnded(GoalType, EntityType, DaysOpen);
        properties["status"] = Snake(Status);
        properties["attainment"] = Snake(Attainment);
        properties["source"] = Snake(Source);
        return properties;
    }
}

/// <summary>A custom project was created. <see cref="HasTarget"/> when it aims at a Legendary Event (the plan
/// wizard); <see cref="IsFirst"/> for the account's first custom project.</summary>
public sealed record ProjectCreated(bool HasTarget, bool IsFirst) : ProductEvent
{
    public override string EventName => "project_created";

    public override IReadOnlyDictionary<string, object> ToProperties() => new Dictionary<string, object>
    {
        ["has_target"] = HasTarget,
        ["is_first"] = IsFirst,
    };
}

/// <summary>A project was archived.</summary>
public sealed record ProjectArchived(bool HasTarget, CountBucket GoalCount, CompletedShare GoalsCompleted, DaysBucket DaysOpen)
    : ProductEvent
{
    public override string EventName => "project_archived";

    public override IReadOnlyDictionary<string, object> ToProperties() =>
        ProjectEnded(HasTarget, GoalCount, GoalsCompleted, DaysOpen);

    internal static Dictionary<string, object> ProjectEnded(
        bool hasTarget, CountBucket goalCount, CompletedShare goalsCompleted, DaysBucket daysOpen) => new()
        {
            ["has_target"] = hasTarget,
            ["goal_count"] = Snake(goalCount),
            ["goals_completed"] = Snake(goalsCompleted),
            ["days_open"] = Snake(daysOpen),
        };
}

/// <summary>A custom project was deleted. <see cref="HasDeletedGoals"/> when its goals were deleted with it rather
/// than moved to the Default project.</summary>
public sealed record ProjectDeleted(
    bool HasTarget, CountBucket GoalCount, CompletedShare GoalsCompleted, DaysBucket DaysOpen, bool HasDeletedGoals)
    : ProductEvent
{
    public override string EventName => "project_deleted";

    public override IReadOnlyDictionary<string, object> ToProperties()
    {
        var properties = ProjectArchived.ProjectEnded(HasTarget, GoalCount, GoalsCompleted, DaysOpen);
        properties["has_deleted_goals"] = HasDeletedGoals;
        return properties;
    }
}

/// <summary>An AI app that players can connect (<c>connected-apps</c>).</summary>
public enum AiApp
{
    Claude,
    ClaudeCode,
}

/// <summary>A tool of the MCP server; its snake_case name is the tool's name.</summary>
public enum AiAppTool
{
    GetRoster,
}

public enum AiAppToolOutcome
{
    Ok,

    /// <summary>The tool answered why it can't help: a wrong filter value, or nothing synced yet.</summary>
    Refused,

    Failed,
}

/// <summary>An AI app got access to a player's data: the player approved it and it collected its key.</summary>
public sealed record AiAppConnected(AiApp App) : ProductEvent
{
    public override string EventName => "ai_app_connected";

    public override IReadOnlyDictionary<string, object> ToProperties() =>
        new Dictionary<string, object> { ["app"] = Snake(App) };
}

/// <summary>A player disconnected an AI app. Access that ends because the app went unused is not reported.</summary>
public sealed record AiAppDisconnected(AiApp App) : ProductEvent
{
    public override string EventName => "ai_app_disconnected";

    public override IReadOnlyDictionary<string, object> ToProperties() =>
        new Dictionary<string, object> { ["app"] = Snake(App) };
}

/// <summary>An AI app called a tool for the player it is connected to.</summary>
public sealed record AiAppToolCalled(AiApp App, AiAppTool Tool, AiAppToolOutcome Outcome) : ProductEvent
{
    public override string EventName => "ai_app_tool_called";

    public override IReadOnlyDictionary<string, object> ToProperties() => new Dictionary<string, object>
    {
        ["app"] = Snake(App),
        ["tool"] = Snake(Tool),
        ["outcome"] = Snake(Outcome),
    };
}
