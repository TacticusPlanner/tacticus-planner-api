using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// The Guild Raid defaults a guild's confirmed leaders set for everyone: the first page per role group, the pages each
/// role group sees, what the summary hides below Whole guild, and the default filters. One row per guild; a guild without one reads the defaults.
/// </summary>
/// <remarks>The page and filter values are the API's enum names, stored as strings: those enums live with the summary
/// in the API project.</remarks>
public class GuildRaidSettings : BaseEntity, IRevisionedEntity
{
    /// <summary>Primary key and foreign key to the registered guild.</summary>
    public GuildId GuildId { get; set; }

    /// <summary>Concurrency token, increased on every save.</summary>
    public long Revision { get; set; }

    /// <summary>The first Guild Raid page for Leaders, Co-Leaders and Officers.</summary>
    public required string FirstPageLeaders { get; set; }

    /// <summary>The first Guild Raid page for Members.</summary>
    public required string FirstPageMembers { get; set; }

    /// <summary>The pages Officers do not see; empty when they see every page. A page added later is shown until a
    /// leader hides it.</summary>
    public List<string> HiddenPagesOfficers { get; set; } = [];

    /// <summary>The pages Members do not see; empty when they see every page.</summary>
    public List<string> HiddenPagesMembers { get; set; } = [];

    /// <summary>Below Whole guild, a team shows on others' top hits, and in the team breakdown at every level, once at
    /// least this many players used it on an encounter; 1 shows every team.</summary>
    public int TeamMinimumPlayers { get; set; } = 3;

    /// <summary>Whether callers below Whole guild with a confirmed claim see the names on others' top hits.</summary>
    public bool ShowNames { get; set; }

    /// <summary>The default boss × rarity pairs; <see langword="null"/> for the automatic pick.</summary>
    public IReadOnlyList<GuildRaidSettingsBossPick>? FilterBosses { get; set; }

    public required string FilterEncounters { get; set; }

    public required string FilterDamage { get; set; }

    public required string FilterKills { get; set; }

    /// <summary>The guild player who saved last; <see langword="null"/> once that player is removed.</summary>
    public GuildPlayerId? UpdatedByPlayerId { get; set; }

    public virtual Guild? Guild { get; set; }

    public virtual GuildPlayer? UpdatedByPlayer { get; set; }
}

/// <summary>One default boss × rarity pair: the main boss's unit set and a difficulty.</summary>
public sealed record GuildRaidSettingsBossPick(string BossId, GuildRaidDifficulty Difficulty);
