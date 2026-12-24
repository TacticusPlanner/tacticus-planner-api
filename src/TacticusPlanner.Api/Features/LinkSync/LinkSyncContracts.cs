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
    LinkOnslaughtSection? Onslaught,
    LinkGuildWarSection? GuildWar = null);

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

/// <summary>
/// The live Guild War in the file: the game's war id, the season the web app resolved for it from the catalog, the war
/// window, the battlefield level, tokens left, the units the player used, and the player's attacks the file shows (the
/// enemy slots they cleared, and their battles still in the file's short battle log). Unit ids and numbers only: no
/// player ids or names.
/// </summary>
public sealed record LinkGuildWarSection(
    string Hash,
    string GameWarId,
    string SeasonId,
    DateTimeOffset StartsOn,
    DateTimeOffset EndsOn,
    int BattlefieldLevel,
    int TokensLeft,
    IReadOnlyList<string> UsedUnitIds,
    IReadOnlyList<LinkGuildWarAttack> Attacks);

/// <summary>
/// One attack the file shows. <c>Key</c> says where it came from (a cleared slot, or a battle log entry) and stays the
/// same across syncs. <c>Result</c> is <c>won</c> or <c>lost</c>. <c>Row</c>/<c>Column</c> is the enemy zone's cell,
/// <c>Slot</c> the defender slot (0–4) in its half. <c>Characters</c>/<c>Mow</c> are the player's lineup when the
/// battle log still has it, else null, and <c>LostUnitIds</c> the lineup units that died.
/// </summary>
public sealed record LinkGuildWarAttack(
    string Key,
    string Result,
    string ZoneId,
    int Row,
    int Column,
    int Slot,
    DateTimeOffset? AttackedAt,
    IReadOnlyList<LinkGuildWarUnit>? Characters,
    LinkGuildWarUnit? Mow,
    IReadOnlyList<string>? LostUnitIds,
    LinkGuildWarEnemy Enemy);

/// <summary>A unit as the file has it: the game's progression index (0–19) and rank (0–20, null for a MoW).</summary>
public sealed record LinkGuildWarUnit(string UnitId, int ProgressionIndex, int? Rank);

/// <summary>The defenders of the attacked slot, the zone buffs on them (with how many zones gave each) and the zone's
/// board this war.</summary>
public sealed record LinkGuildWarEnemy(
    IReadOnlyList<LinkGuildWarEnemyUnit> Characters,
    LinkGuildWarEnemyUnit? Mow,
    IReadOnlyList<LinkGuildWarBuff> Buffs,
    string? BoardId);

/// <summary>A defender: progression, rank (null for a MoW), maximum Health with the zone buffs, and whether it died in
/// this attack (known for a cleared slot).</summary>
public sealed record LinkGuildWarEnemyUnit(string UnitId, int ProgressionIndex, int? Rank, int? HealthMax, bool? Killed);

public sealed record LinkGuildWarBuff(string Id, int Count);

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
    LinkSyncSectionResult? Onslaught,
    LinkSyncSectionResult? GuildWar);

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
