namespace TacticusPlanner.Api.Features.LinkSync;

/// <summary>
/// The parsed sections of the player's game file (<c>user_progression.json</c>), sent by the web app after a Link
/// sync or a file upload. Ids, indices and numbers only; the API maps them to planner ids.
/// </summary>
public sealed record LinkSyncRequest(
    int ContractVersion,
    string Source,
    string? LinkVersion,
    DateTimeOffset FileWrittenAt,
    LinkSyncSections Sections);

public sealed record LinkSyncSections(
    LinkIncursionSection? Incursion,
    LinkCampaignsSection? Campaigns,
    LinkOnslaughtSection? Onslaught);

/// <summary>Incursion progress of every MoW in the file. <c>NodeIndex</c> is the run-map node of the tier.</summary>
public sealed record LinkIncursionSection(string Hash, IReadOnlyList<LinkIncursionMow> Mows);

public sealed record LinkIncursionMow(string MowId, IReadOnlyList<LinkIncursionTier> Tiers);

public sealed record LinkIncursionTier(int TierIndex, IReadOnlyList<LinkIncursionLevel> Levels);

public sealed record LinkIncursionLevel(int NodeIndex, int Stars);

/// <summary>Regular campaign progress. <c>BattleIndex</c> is the catalog battle index of the group.</summary>
public sealed record LinkCampaignsSection(string Hash, IReadOnlyList<LinkCampaignGroup> Groups);

public sealed record LinkCampaignGroup(string GroupId, IReadOnlyList<LinkCampaignBattle> Battles);

public sealed record LinkCampaignBattle(int BattleIndex, int Stars, bool LightningVictory);

/// <summary>Each alliance's highest unlocked Onslaught tier, the game's linear 1-21.</summary>
public sealed record LinkOnslaughtSection(string Hash, IReadOnlyList<LinkOnslaughtAlliance> Alliances);

public sealed record LinkOnslaughtAlliance(string Alliance, int HighestUnlockedTier);

/// <summary>What a sync did with one section.</summary>
public sealed record LinkSyncSectionResult(string Status, int Written, int Skipped)
{
    public const string Updated = "updated";
    public const string Unchanged = "unchanged";
    public const string OlderThanLastSync = "olderThanLastSync";
}

public sealed record LinkSyncSectionResults(
    LinkSyncSectionResult? Incursion,
    LinkSyncSectionResult? Campaigns,
    LinkSyncSectionResult? Onslaught);

public sealed record LinkSyncResponse(DateTimeOffset SyncedAt, long Revision, LinkSyncSectionResults Sections);

public sealed record LinkSyncSectionStateResponse(
    string Name,
    string Hash,
    DateTimeOffset FileWrittenAt,
    DateTimeOffset SyncedAt);

/// <summary>The profile's last Link sync.</summary>
public sealed record LinkSyncStateResponse(
    DateTimeOffset SyncedAt,
    string Source,
    string? LinkVersion,
    DateTimeOffset FileWrittenAt,
    IReadOnlyList<LinkSyncSectionStateResponse> Sections);
