using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Domain.PlayerData;

/// <summary>
/// The profile's last Tacticus Planner Link sync: when the game file was written and synced, where it came from,
/// and per section the hash and times of its last write. One row per profile, deleted with it. The game data
/// itself is written into <see cref="PlayerDataOverride"/>; this row only records the sync.
/// </summary>
public class LinkSyncState : BaseEntity<ProfileId>
{
    public DateTimeOffset SyncedAt { get; set; }

    /// <summary><c>link</c> (the tray app) or <c>upload</c> (a file the player picked).</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>The Link app version; null for an upload.</summary>
    public string? LinkVersion { get; set; }

    /// <summary>The game file's write time.</summary>
    public DateTimeOffset FileWrittenAt { get; set; }

    public List<LinkSyncSectionRecord> Sections { get; set; } = [];
}

/// <summary>The last write of one section (<c>incursion</c>, <c>campaigns</c> or <c>onslaught</c>).</summary>
public sealed class LinkSyncSectionRecord
{
    public string Name { get; set; } = string.Empty;

    /// <summary>SHA-256 of the section's canonical JSON, computed by the client.</summary>
    public string Hash { get; set; } = string.Empty;

    public DateTimeOffset FileWrittenAt { get; set; }

    public DateTimeOffset SyncedAt { get; set; }
}
