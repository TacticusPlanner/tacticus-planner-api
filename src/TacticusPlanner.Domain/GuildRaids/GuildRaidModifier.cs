using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// A guild's free-text boss or prime modifier for one encounter of a stored season, keyed by the encounter's position:
/// difficulty, set and encounter index, as the summary's enemies carry it.
/// </summary>
/// <remarks>
/// Belongs to the season row, so it goes with the season. The position names an encounter only through the season's
/// configuration, which a later read can replace, so the text also keeps the unit it was written for and shows only
/// while that unit still holds the position: a text never moves to another boss.
/// </remarks>
public class GuildRaidModifier : BaseEntity
{
    public const int MaxTextLength = 60;

    public GuildRaidSeasonId GuildRaidSeasonId { get; set; }

    public GuildRaidDifficulty Difficulty { get; set; }

    public int Set { get; set; }

    public int EncounterIndex { get; set; }

    /// <summary>The unit set at this position when the text was saved.</summary>
    public required string UnitSetId { get; set; }

    /// <summary>Trimmed, at most <see cref="MaxTextLength"/> characters, never blank.</summary>
    public required string Text { get; set; }

    public virtual GuildRaidSeason? Season { get; set; }
}
