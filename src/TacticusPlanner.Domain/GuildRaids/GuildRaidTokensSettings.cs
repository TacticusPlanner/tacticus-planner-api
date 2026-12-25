namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>How a guild counts a season's raid tokens: a fixed number, or tokens per day over the season's token
/// days. Stored in <see cref="GuildRaidSettings"/> by name: renaming a member needs a data migration.</summary>
public enum GuildRaidTokensMode
{
    Fixed,
    PerDay,
}

/// <summary>
/// The guild's expectations for raid tokens, which colour the Tokens page (spec: guild-raid-settings). Both
/// <see cref="PerSeason"/> and <see cref="PerDay"/> are kept whatever the <see cref="Mode"/>, so switching modes keeps
/// the other value.
/// </summary>
public sealed record GuildRaidTokensSettings
{
    public const int MinPerSeason = 1;
    public const int MaxPerSeason = 100;
    public const int MinPerDay = 1;
    public const int MaxPerDay = 10;

    /// <summary>Nothing stored: 2 tokens a day over a 14-day cycle, 28 a season.</summary>
    public static readonly GuildRaidTokensSettings Default = new();

    public GuildRaidTokensMode Mode { get; init; } = GuildRaidTokensMode.Fixed;

    public int PerSeason { get; init; } = 28;

    public int PerDay { get; init; } = 2;

    /// <summary>A player who spends this many or more spent in full.</summary>
    public int FullSpendAt { get; init; } = 26;

    /// <summary>A player who spends fewer falls short; at most <see cref="FullSpendAt"/>.</summary>
    public int WarnBelow { get; init; } = 23;

    /// <summary>Whether each player may colour the Tokens page with their own bands.</summary>
    public bool AllowPersonalBands { get; init; } = true;

    /// <summary>Whether Warn below is 0 or more and at most Full spend at.</summary>
    public static bool BandsAreOrdered(int warnBelow, int fullSpendAt) => warnBelow >= 0 && warnBelow <= fullSpendAt;

    /// <summary>The bands' one rule, for a guild's and a player's own: 0 ≤ Warn below ≤ Full spend at ≤
    /// <paramref name="maximum"/>.</summary>
    public static bool BandsAreValid(int warnBelow, int fullSpendAt, int maximum) =>
        BandsAreOrdered(warnBelow, fullSpendAt) && fullSpendAt <= maximum;

    /// <summary>A season's tokens: <see cref="PerSeason"/>, or <see cref="PerDay"/> × <paramref name="tokenDays"/> per
    /// day, falling back to <see cref="PerSeason"/> when the token days are unknown.</summary>
    public int TokensPerSeason(int? tokenDays) =>
        Mode == GuildRaidTokensMode.PerDay && tokenDays is { } days ? PerDay * days : PerSeason;
}
