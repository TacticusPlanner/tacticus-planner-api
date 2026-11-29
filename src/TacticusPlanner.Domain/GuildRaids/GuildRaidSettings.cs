using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// The Guild Raid defaults a guild's confirmed leaders set for everyone: the first page per role group and the
/// default filters. One row per guild; a guild without one reads the defaults.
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
