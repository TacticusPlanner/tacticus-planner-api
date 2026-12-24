using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Domain.PlayerData;

/// <summary>
/// The profile's last Tacticus Planner Link sync that wrote something: when the game file was written and synced,
/// where it came from, and per section the hash and times of its last write. One row per profile, deleted with it.
/// The game data itself is written into <see cref="PlayerDataOverride"/>; this row only records the sync.
/// </summary>
public class LinkSyncState : BaseEntity<ProfileId>, IRevisionedEntity
{
    /// <summary>Concurrency token: two syncs that read the same row cannot both save it.</summary>
    public long Revision { get; set; }

    public DateTimeOffset SyncedAt { get; set; }

    public LinkSyncSource Source { get; set; }

    /// <summary>The Link app version; null for an upload.</summary>
    public string? LinkVersion { get; set; }

    /// <summary>The newest game file write time any sync wrote; only moves forward.</summary>
    public DateTimeOffset FileWrittenAt { get; set; }

    public List<LinkSyncSectionRecord> Sections { get; set; } = [];
}

/// <summary>Where the synced game file came from. Stored by name.</summary>
public enum LinkSyncSource
{
    /// <summary>Read through the Tacticus Planner Link tray app.</summary>
    Link,

    /// <summary>A file the player picked in the web app.</summary>
    Upload,
}

/// <summary>A part of the game file that Link sync writes. Stored by name.</summary>
public enum LinkSyncSection
{
    Incursion,
    Campaigns,
    Onslaught,
    GuildWar,
}

/// <summary>The last write of one section.</summary>
public sealed class LinkSyncSectionRecord
{
    public LinkSyncSection Name { get; set; }

    /// <summary>SHA-256 of the section's canonical JSON, computed by the client.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>
    /// The game catalog version the section was mapped with. A newer catalog can map records the old one skipped,
    /// so the same hash under another catalog version is written again.
    /// </summary>
    public string CatalogVersion { get; set; } = string.Empty;

    public DateTimeOffset FileWrittenAt { get; set; }

    public DateTimeOffset SyncedAt { get; set; }
}
