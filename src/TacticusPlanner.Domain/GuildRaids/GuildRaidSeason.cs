using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// Durable normalized snapshot of one upstream Guild Raid season for one registered guild.
/// </summary>
public class GuildRaidSeason : BaseEntity<GuildRaidSeasonId>
{
    /// <summary>
    /// Registered guild that owns this snapshot; combined with <see cref="SeasonNumber"/> it is unique.
    /// </summary>
    public GuildId GuildId { get; set; }

    /// <summary>
    /// Positive upstream season sequence number, for example <c>56</c>.
    /// </summary>
    public int SeasonNumber { get; set; }

    /// <summary>
    /// Loosely typed upstream/catalog key used to resolve the encounter sequence,
    /// for example <c>guild_boss_season_config_5</c>.
    /// </summary>
    public required string SeasonConfigId { get; set; }

    /// <summary>
    /// UTC instant of the most recent successful upstream response that contained this season.
    /// </summary>
    public DateTimeOffset ObservedAt { get; set; }

    /// <summary>
    /// When the season was read after it ended and its hits are complete; <see langword="null"/> otherwise.
    /// </summary>
    public DateTimeOffset? FinalizedAt { get; set; }

    /// <summary>Whether the season's hits or only its summary rows are stored.</summary>
    public GuildRaidSeasonDetail Detail { get; set; } = GuildRaidSeasonDetail.Full;

    /// <summary>Whether refreshes stored the season or it was loaded afterwards as a summary.</summary>
    public GuildRaidSeasonSource Source { get; set; } = GuildRaidSeasonSource.Observed;

    /// <summary>
    /// Registered guild navigation for <see cref="GuildId"/>.
    /// </summary>
    public virtual Guild? Guild { get; set; }

    /// <summary>
    /// All idempotently persisted upstream attacks observed for this guild and season.
    /// </summary>
    public virtual ICollection<GuildRaidAttack> Attacks { get; set; } = new List<GuildRaidAttack>();

    /// <summary>The loops of a <see cref="GuildRaidSeasonDetail.Summary"/> season, computed from its hits when it was
    /// summarised or loaded; <see langword="null"/> for a <see cref="GuildRaidSeasonDetail.Full"/> season, whose loops
    /// come from its hits.</summary>
    public IReadOnlyList<GuildRaidSeasonLoop>? SummaryLoops { get; set; }

    /// <summary>The summary rows of a <see cref="GuildRaidSeasonDetail.Summary"/> season.</summary>
    public virtual ICollection<GuildRaidSeasonSummaryRow> SummaryRows { get; set; } = new List<GuildRaidSeasonSummaryRow>();
}
