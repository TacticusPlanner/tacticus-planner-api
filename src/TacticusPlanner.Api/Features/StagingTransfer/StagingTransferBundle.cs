using TacticusPlanner.Domain.EventShops;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.GuildWars;
using TacticusPlanner.Domain.LegendaryEvents;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.Projects;
using TacticusPlanner.Domain.RosterSnapshots;
using TacticusPlanner.Domain.Teams;
using TacticusPlanner.Domain.UserSettings;

namespace TacticusPlanner.Api.Features.StagingTransfer;

/// <summary>
/// One production profile's planner data, as production exports it and staging imports it. Staging runs newer
/// code than production, so the bundle is read leniently (unknown members ignored, missing ones defaulted) and
/// <see cref="FormatVersion"/> is bumped only for a change an older reader would misinterpret.
/// </summary>
/// <remarks>
/// Deliberately absent: the Tacticus API key and user id (secrets the tester re-enters on staging), the
/// player-data snapshot (re-synced from Tacticus), and guild data (guild-scoped, registered with a guild key).
/// Ids are production's; staging assigns its own on import and rewrites every reference.
/// </remarks>
public sealed record StagingTransferBundle
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; init; } = CurrentFormatVersion;

    public DateTimeOffset ExportedAt { get; init; }

    public string DisplayName { get; init; } = string.Empty;

    public UserSettingsData? Settings { get; init; }

    public StagingTransferOverrides? Overrides { get; init; }

    public List<StagingTransferGoal> Goals { get; init; } = [];

    public List<StagingTransferProject> Projects { get; init; } = [];

    public List<StagingTransferLegendaryEventPlan> LegendaryEventPlans { get; init; } = [];

    public List<StagingTransferLegendaryEventRunRecord> LegendaryEventRunRecords { get; init; } = [];

    public List<StagingTransferPersonalRosterSnapshot> PersonalRosterSnapshots { get; init; } = [];

    public List<StagingTransferEventShopPlan> EventShopPlans { get; init; } = [];

    /// <summary>The profile's teams in their order; empty in bundles exported before teams existed.</summary>
    public List<StagingTransferTeam> Teams { get; init; } = [];

    /// <summary>The profile's Guild Wars, oldest first; at most one has no <c>endedAt</c>. Empty in bundles exported
    /// before wars existed.</summary>
    public List<StagingTransferGuildWar> GuildWars { get; init; } = [];
}

public sealed record StagingTransferOverrides
{
    public List<CampaignEventProgressOverrideRecord> CampaignEventProgress { get; init; } = [];

    public List<OnslaughtProgressOverrideRecord> OnslaughtProgress { get; init; } = [];

    public List<BattleProgressOverrideRecord> BattleProgress { get; init; } = [];

    public List<IncursionBattleProgressOverrideRecord> IncursionBattleProgress { get; init; } = [];
}

public sealed record StagingTransferGoal
{
    public Guid Id { get; init; }

    public GoalEntityType EntityType { get; init; }

    public string EntityId { get; init; } = string.Empty;

    public GoalType GoalType { get; init; }

    public GoalStatus Status { get; init; }

    public int? GlobalPriority { get; init; }

    public string? Notes { get; init; }

    public GoalConfig Config { get; init; } = new();

    public GoalSnapshot? Snapshot { get; init; }

    public List<Guid> DependsOn { get; init; } = [];

    public List<Guid> LinkedGoalIds { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record StagingTransferProject
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public string? Color { get; init; }

    public ProjectStatus Status { get; init; }

    public ProjectType Type { get; init; }

    public ProjectTargetKind? TargetKind { get; init; }

    public string? TargetEventId { get; init; }

    /// <summary>The target's run; absent (null) in bundles exported before project target runs.</summary>
    public int? TargetRun { get; init; }

    /// <summary>The target's points; absent (null) in bundles exported before project target points.</summary>
    public int? TargetPoints { get; init; }

    /// <summary>The project's place in the list; absent (0) in bundles exported before project ordering.</summary>
    public int SortOrder { get; init; }

    public List<Guid> GoalIds { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record StagingTransferLegendaryEventPlan
{
    public string EventId { get; init; } = string.Empty;

    public string CatalogVersion { get; init; } = string.Empty;

    public string? Notes { get; init; }

    public bool ShowPaidOptions { get; init; }

    public List<LegendaryEventTeamRecord> Teams { get; init; } = [];

    public List<LegendaryEventRunProgress> Runs { get; init; } = [];

    public List<LegendaryEventObjectiveAnnotation> Annotations { get; init; } = [];
}

public sealed record StagingTransferEventShopPlan
{
    public string EventId { get; init; } = string.Empty;

    public string CatalogVersion { get; init; } = string.Empty;

    public List<EventShopCartEntry> Entries { get; init; } = [];
}

public sealed record StagingTransferLegendaryEventRunRecord
{
    public string EventId { get; init; } = string.Empty;

    public int Run { get; init; }

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset ProgressAt { get; init; }

    public string CatalogVersion { get; init; } = string.Empty;

    public int Points { get; init; }

    public LegendaryEventRunRecordLanes Lanes { get; init; } = new();

    public List<LegendaryEventTeamRecord> Teams { get; init; } = [];

    public RosterSnapshot Roster { get; init; } = new();
}

public sealed record StagingTransferPersonalRosterSnapshot
{
    public string Name { get; init; } = string.Empty;

    public RosterSnapshotSource Source { get; init; }

    public DateTimeOffset TakenAt { get; init; }

    /// <summary>Set exactly on a <see cref="RosterSnapshotSource.V1Import"/> snapshot, which needs one. Absent from
    /// bundles exported before it was added; the importer then makes one up.</summary>
    public string? ImportKey { get; init; }

    public RosterSnapshot Roster { get; init; } = new();
}

/// <summary>A personal team (<c>personal-teams</c>). Its position is its place in <see cref="StagingTransferBundle.Teams"/>.</summary>
public sealed record StagingTransferTeam
{
    public string Name { get; init; } = string.Empty;

    public List<TeamMode> Modes { get; init; } = [];

    public List<string> CharacterIds { get; init; } = [];

    public int? FlexStartIndex { get; init; }

    public List<string> MowIds { get; init; } = [];

    public int? MowFlexStartIndex { get; init; }

    public string? CampaignGroupId { get; init; }

    public List<string> IncursionMowIds { get; init; } = [];

    public string? Notes { get; init; }

    public TeamRarityCap? RarityCap { get; init; }

    public string? SurvivalEventKey { get; init; }

    /// <summary>Set on a team imported from V1, so a V1 import re-run on staging still skips it.</summary>
    public string? ImportKey { get; init; }
}

/// <summary>A Guild War (<c>guild-war-offense</c>) with its attacks, oldest first.</summary>
public sealed record StagingTransferGuildWar
{
    public string SeasonId { get; init; } = string.Empty;

    public int BattlefieldLevel { get; init; }

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }

    public List<StagingTransferGuildWarAttack> Attacks { get; init; } = [];

    /// <summary>The Link sync fields (<c>link-sync</c>); null on a war only logged by hand.</summary>
    public string? GameWarId { get; init; }

    public DateTimeOffset? GameWarEndsAt { get; init; }

    public int? SyncedTokensUsed { get; init; }

    public List<string>? SyncedUnitIds { get; init; }

    public DateTimeOffset? SyncedAt { get; init; }
}

public sealed record StagingTransferGuildWarAttack
{
    public DateTimeOffset AttackedAt { get; init; }

    public string ZoneId { get; init; } = string.Empty;

    public int Slot { get; init; }

    public GuildWarRarity RarityCap { get; init; }

    public GuildWarLineup Lineup { get; init; } = new();

    public GuildWarAttackResult? Result { get; init; }

    public List<string>? LostUnitIds { get; init; }

    public GuildWarEnemy? Enemy { get; init; }

    public string? Notes { get; init; }

    /// <summary>The index in the war's <see cref="StagingTransferGuildWar.Attacks"/> of the attack this one continues,
    /// or null. Ids are not kept across environments, so the link travels as a position.</summary>
    public int? PreviousAttackIndex { get; init; }

    public int? Row { get; init; }

    public int? Column { get; init; }

    /// <summary>Where a Link sync found the attack; null for one logged by hand.</summary>
    public string? SourceKey { get; init; }

    /// <summary>Whether the lineup came from the game file (a sync keeps it up to date).</summary>
    public bool LineupFromSync { get; init; }
}
