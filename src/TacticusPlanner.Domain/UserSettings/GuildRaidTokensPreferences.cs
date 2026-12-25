namespace TacticusPlanner.Domain.UserSettings;

/// <summary>How the Guild Raid Tokens page colours its cells. Stored in <see cref="UserSettingsData"/> by name:
/// renaming a member needs a data migration.</summary>
public enum GuildRaidTokensColourBy
{
    Thresholds,
    Gradient,
}

/// <summary>The player's own view of the Guild Raid Tokens page (see <see cref="UserSettingsData.GuildRaidTokens"/>).
/// </summary>
public sealed class GuildRaidTokensPreferences
{
    public GuildRaidTokensColourBy ColourBy { get; init; }

    /// <summary>The player's own bands, or null while they use their guild's.</summary>
    public GuildRaidTokensBands? Bands { get; init; }

    /// <summary>The same values as a new instance: EF tracks the stored one with its settings, so a replacement
    /// <see cref="UserSettingsData"/> can't share it.</summary>
    public GuildRaidTokensPreferences Copy() => new()
    {
        ColourBy = ColourBy,
        Bands = Bands is null ? null : new() { FullSpendAt = Bands.FullSpendAt, WarnBelow = Bands.WarnBelow },
    };
}

/// <summary>A player's own Tokens colour bands, always set together.</summary>
public sealed class GuildRaidTokensBands
{
    public int FullSpendAt { get; init; }

    public int WarnBelow { get; init; }
}
