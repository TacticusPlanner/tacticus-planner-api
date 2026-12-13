namespace TacticusPlanner.Domain.GuildRaids.Enums;

/// <summary>How a Guild Raid season came to be stored (spec: guild-raid-season-history).</summary>
public enum GuildRaidSeasonSource
{
    /// <summary>Stored by raid refreshes while it was live or as the season that ended.</summary>
    Observed,

    /// <summary>Loaded afterwards from Tacticus as a summary.</summary>
    Loaded,
}
