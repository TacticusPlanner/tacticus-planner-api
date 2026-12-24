using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Domain.UserSettings;

/// <summary>Renamed from <c>PlanningSettings</c> — a home for account-wide user preferences, not only
/// Goals planning knobs. <see cref="Settings"/> is a nested JSON value object (rather than flat columns)
/// so future knobs don't each need their own migration.</summary>
public class UserSettings : BaseEntity<ProfileId>, IRevisionedEntity
{
    public long Revision { get; set; }

    public UserSettingsData Settings { get; set; } = new();

    public virtual Profile? Profile { get; set; }
}

/// <summary>The nested, JSON-serialized settings payload (see <see cref="UserSettings.Settings"/>).</summary>
public sealed class UserSettingsData
{
    public const int DefaultDailyEnergy = 288;
    public const string DefaultXpBookRarity = "Legendary";
    public const int MaxXpPerDay = 100_000_000;

    public static readonly IReadOnlySet<int> SupportedDailyEnergy =
        new HashSet<int> { 288, 378, 438, 538, 638, 738, 838, 938 };

    public static readonly IReadOnlySet<string> SupportedXpBookRarity =
        new HashSet<string> { "Common", "Uncommon", "Rare", "Epic", "Legendary", "Mythic" };

    public int DailyEnergy { get; set; } = DefaultDailyEnergy;

    public string XpBookRarity { get; set; } = DefaultXpBookRarity;

    /// <summary>Legacy: whether the player watches the daily Legendary Event ad, from before
    /// <see cref="Preferences"/>. Only read (false reads as <see cref="UserPreferences.LegendaryEventSkipDailyAds"/>);
    /// every write clears it (<see cref="FoldLegacy"/>).</summary>
    public bool? WatchAds { get; set; }

    /// <summary>On/off account preferences as one bitmask (a row saved before this field existed reads as
    /// <see cref="UserPreferences.None"/>).</summary>
    public UserPreferences Preferences { get; set; }

    /// <summary>The Legendary Event unit tile parts the player hides (a row saved before this field existed
    /// reads as <see cref="LegendaryEventTileParts.None"/>: every part shown).</summary>
    public LegendaryEventTileParts LegendaryEventTileHidden { get; set; }

    /// <summary>The raid locations no plan may use, as <see cref="RaidLocation.ToStored"/> values. Null or empty (the
    /// default, and a row saved before this field existed) allows every location. Read and written through
    /// <see cref="ExcludedLocations"/>.</summary>
    public List<string>? ExcludedRaidLocations { get; set; }

    /// <summary>The XP a day the player typed, zero to count none. Null (the default, and a row saved before this field
    /// existed) means it comes from <see cref="XpIncomeCalculator"/>, or is not known when that is null too.</summary>
    public int? XpPerDay { get; set; }

    /// <summary>The player's saved XP income calculator answers; null until they save some.</summary>
    public XpIncomeCalculator? XpIncomeCalculator { get; set; }

    /// <summary>The preferences with the legacy <see cref="WatchAds"/> folded in.</summary>
    public UserPreferences EffectivePreferences =>
        WatchAds == false ? Preferences | UserPreferences.LegendaryEventSkipDailyAds : Preferences;

    /// <summary>Moves the legacy <see cref="WatchAds"/> into <see cref="Preferences"/> and clears it. Every writer
    /// calls this first and then sets only the properties it changes on this object, so what it doesn't know about
    /// is kept.</summary>
    public void FoldLegacy()
    {
        Preferences = EffectivePreferences;
        WatchAds = null;
    }

    /// <summary>The excluded raid locations, each once, by material then campaign type; a stored value this version
    /// doesn't know is dropped.</summary>
    public IReadOnlyList<RaidLocation> ExcludedLocations() =>
        [.. InOrder((ExcludedRaidLocations ?? []).Select(RaidLocation.FromStored).OfType<RaidLocation>())];

    /// <summary>The stored form of a set of excluded raid locations.</summary>
    public static List<string> ToStoredLocations(IEnumerable<RaidLocation> locations) =>
        [.. InOrder(locations).Select(location => location.ToStored())];

    private static IEnumerable<RaidLocation> InOrder(IEnumerable<RaidLocation> locations) =>
        locations.Distinct().OrderBy(location => location.Material).ThenBy(location => location.CampaignType);
}

/// <summary>On/off account preferences, stored as a bitmask. Every flag is off by default, so a preference
/// whose default is "on" is named for its opposite (<see cref="LegendaryEventSkipDailyAds"/>). Add a flag with
/// the next free bit; never reuse or renumber one.</summary>
[Flags]
public enum UserPreferences : long
{
    None = 0,

    /// <summary>Legendary Event planners include paid options (premium missions, the event bundle and bought
    /// shards) in every event.</summary>
    LegendaryEventShowPaidOptions = 1L << 0,

    /// <summary>The player doesn't watch the daily ad, so Legendary Event plans leave out the ad token.</summary>
    LegendaryEventSkipDailyAds = 1L << 1,

    /// <summary>The player keeps their raid tokens and bomb readiness from their guild (off: shared).</summary>
    GuildRaidHideReadiness = 1L << 2,

    /// <summary>Raid plans and farming estimates leave out battles the player can't raid yet (fewer than 3
    /// medals). The API only stores the choice; the client plans.</summary>
    PlanRaidableOnly = 1L << 3,

    /// <summary>Every plan farms the materials of all goals as one list instead of goal by goal in priority
    /// order.</summary>
    PlanCombineGoals = 1L << 4,

    /// <summary>Among locations that cost the same energy per item, every plan farms only the ones that take the
    /// fewest raids.</summary>
    PlanFewerRaids = 1L << 5,
}

/// <summary>The parts of a Legendary Event unit tile (V1's "Unit tile view"), stored as a bitmask of the parts the
/// player hides, so every part shows by default. A tile shows its portrait or its name; which one the client keeps
/// when both are hidden is its own. Add a part with the next free bit; never reuse or renumber one.</summary>
[Flags]
public enum LegendaryEventTileParts : long
{
    None = 0,
    Portrait = 1L << 0,
    Name = 1L << 1,
    Rarity = 1L << 2,
    Rank = 1L << 3,

    /// <summary>The tile's tint in the unit's rank colour.</summary>
    RankShading = 1L << 4,
    ActiveAbility = 1L << 5,
    PassiveAbility = 1L << 6,

    /// <summary>The Healer and Mechanic trait icons.</summary>
    SupportTraits = 1L << 7,

    /// <summary>The equipped relic.</summary>
    Relic = 1L << 8,
}
