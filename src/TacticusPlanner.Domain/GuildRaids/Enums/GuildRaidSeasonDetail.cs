namespace TacticusPlanner.Domain.GuildRaids.Enums;

/// <summary>How much of a stored Guild Raid season is kept (spec: guild-raid-season-history).</summary>
public enum GuildRaidSeasonDetail
{
    /// <summary>Every hit is stored.</summary>
    Full,

    /// <summary>Only the season's summary rows are stored; its hits were deleted or never stored.</summary>
    Summary,

    /// <summary>Listed only, never stored: Tacticus can serve the season and it can be loaded as a summary.</summary>
    NotLoaded,
}
