using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// A guild's free-text boss or prime modifier for one encounter of a season, keyed by the encounter's position:
/// difficulty, set and encounter index, as the summary's enemies carry it.
/// </summary>
public class GuildRaidModifier : BaseEntity
{
    public const int MaxTextLength = 60;

    public GuildId GuildId { get; set; }

    public int SeasonNumber { get; set; }

    public GuildRaidDifficulty Difficulty { get; set; }

    public int Set { get; set; }

    public int EncounterIndex { get; set; }

    /// <summary>Trimmed, at most <see cref="MaxTextLength"/> characters, never blank.</summary>
    public required string Text { get; set; }

    public virtual Guild? Guild { get; set; }
}
