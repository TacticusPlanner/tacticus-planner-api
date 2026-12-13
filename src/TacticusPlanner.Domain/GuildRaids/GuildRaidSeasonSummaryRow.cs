using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// One player's hits on one enemy position of a summarised season, of one damage type, kill flag and team (spec:
/// guild-raid-season-history, "A summary keeps what the season's figures need"). Immutable once written.
/// </summary>
public class GuildRaidSeasonSummaryRow
{
    public GuildRaidSeasonSummaryRowId Id { get; set; }

    /// <summary>Owning season; rows are deleted with it.</summary>
    public GuildRaidSeasonId GuildRaidSeasonId { get; set; }

    /// <summary>Keyed hash of the player's Tacticus user id, as on a stored hit.</summary>
    public required TacticusUserIdHash TacticusUserIdHash { get; set; }

    /// <summary>Last four characters of the player's Tacticus user id; null when the hits had none.</summary>
    public string? TacticusUserIdSuffix { get; set; }

    public GuildRaidDifficulty Difficulty { get; set; }

    public int Set { get; set; }

    /// <summary>0 the boss, 1 the left prime, 2 the right prime.</summary>
    public int EncounterIndex { get; set; }

    public GuildRaidEncounterType EncounterType { get; set; }

    public required string UnitSetId { get; set; }

    /// <summary>The boss the encounter belongs to, fixed when the row is built; <see langword="null"/> when it was
    /// unknown then (the hits then match no boss pick, as on a full season).</summary>
    public string? BossId { get; set; }

    public GuildRaidDamageType DamageType { get; set; }

    /// <summary>Whether these hits left their enemy at 0 HP.</summary>
    public bool IsKill { get; set; }

    public int Hits { get; set; }

    public long Damage { get; set; }

    /// <summary>The highest single hit's damage.</summary>
    public int MaxDamage { get; set; }

    /// <summary>The highest hit's units, positions and power, as <see cref="GuildRaidTeamCode"/>. The row's team is
    /// these units' team, as every hit of a row used the same one.</summary>
    public required string BestTeam { get; set; }

    public virtual GuildRaidSeason? Season { get; set; }
}
