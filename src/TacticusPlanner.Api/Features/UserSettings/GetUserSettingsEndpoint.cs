using System.Text.Json.Serialization;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Persistence;
using LegendaryEventTileParts = TacticusPlanner.Domain.UserSettings.LegendaryEventTileParts;
using RaidLocation = TacticusPlanner.Domain.UserSettings.RaidLocation;
using UserPreferences = TacticusPlanner.Domain.UserSettings.UserPreferences;
using UserSettingsData = TacticusPlanner.Domain.UserSettings.UserSettingsData;
using UserSettingsEntity = TacticusPlanner.Domain.UserSettings.UserSettings;
using XpIncomeCalculator = TacticusPlanner.Domain.UserSettings.XpIncomeCalculator;

namespace TacticusPlanner.Api.Features.UserSettings;

public sealed class GetUserSettingsEndpoint : EndpointWithoutRequest<UserSettingsResponse>
{
    public override void Configure()
    {
        Get("settings");
        Summary(summary => summary.Summary = "Gets the current profile's user settings.");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var profileId = ProcessorState<CurrentUserState>().ProfileId;
        if (profileId is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var profileIdValue = profileId.Value;
        var db = Resolve<PlannerDbContext>();
        var settings = await db.UserSettings.FirstOrDefaultAsync(entity => entity.Id == profileIdValue, ct);
        if (settings is null)
        {
            settings = new UserSettingsEntity { Id = profileIdValue };
            db.UserSettings.Add(settings);
            await db.SaveChangesAsync(ct);
        }

        await Send.OkAsync(UserSettingsResponse.From(settings), ct);
    }
}

/// <summary>The rarity of XP book the planner spends; stored by name.</summary>
public enum XpBookRarity
{
    Common,
    Uncommon,
    Rare,
    Epic,
    Legendary,
    Mythic,
}

/// <summary>One on/off account preference (a <see cref="UserPreferences"/> flag); listed in
/// <see cref="UserSettingsResponse.Preferences"/> when it is on.</summary>
public enum UserPreference
{
    /// <inheritdoc cref="UserPreferences.LegendaryEventShowPaidOptions"/>
    LegendaryEventShowPaidOptions,

    /// <inheritdoc cref="UserPreferences.LegendaryEventSkipDailyAds"/>
    LegendaryEventSkipDailyAds,

    /// <inheritdoc cref="UserPreferences.GuildRaidHideReadiness"/>
    GuildRaidHideReadiness,

    /// <inheritdoc cref="UserPreferences.PlanRaidableOnly"/>
    PlanRaidableOnly,

    /// <inheritdoc cref="UserPreferences.PlanCombineGoals"/>
    PlanCombineGoals,

    /// <inheritdoc cref="UserPreferences.PlanFewerRaids"/>
    PlanFewerRaids,
}

/// <summary>A part of a Legendary Event unit tile (a <see cref="LegendaryEventTileParts"/> flag); listed in
/// <see cref="UserSettingsResponse.LegendaryEventTileHidden"/> when the player hides it.</summary>
public enum LegendaryEventTilePart
{
    Portrait,
    Name,
    Rarity,
    Rank,
    RankShading,
    ActiveAbility,
    PassiveAbility,
    SupportTraits,
    Relic,
}

/// <summary>The XP a player earns, which dates the levels their goals need.</summary>
/// <param name="XpPerDay">The XP a day the player typed, zero to count none. Null means the calculator's answers
/// decide, or that the income is not known when there are none.</param>
/// <param name="Calculator">The saved calculator answers; kept while <paramref name="XpPerDay"/> is used.</param>
public sealed record XpIncome(
    [property: JsonRequired] int? XpPerDay,
    [property: JsonRequired] XpIncomeCalculator? Calculator);

/// <param name="Preferences">The account preferences that are on, each once, in declaration order (default
/// none).</param>
/// <param name="LegendaryEventTileHidden">The Legendary Event unit tile parts the player hides, each once, in
/// declaration order (default none: every part shows).</param>
/// <param name="ExcludedRaidLocations">The raid locations no plan may use, each once, by material then campaign type
/// (default none: every location is allowed).</param>
/// <param name="XpIncome">The XP the player earns (default empty: not known).</param>
public sealed record UserSettingsResponse(
    int DailyEnergy,
    XpBookRarity XpBookRarity,
    UserPreference[] Preferences,
    long Revision,
    LegendaryEventTilePart[] LegendaryEventTileHidden,
    RaidLocation[] ExcludedRaidLocations,
    XpIncome XpIncome)
{
    public static UserSettingsResponse From(UserSettingsEntity settings) =>
        new(
            settings.Settings.DailyEnergy,
            NormalizeXpBookRarity(settings.Settings.XpBookRarity),
            ToList(settings.Settings.EffectivePreferences),
            settings.Revision,
            ToTileList(settings.Settings.LegendaryEventTileHidden),
            [.. settings.Settings.ExcludedLocations()],
            new XpIncome(settings.Settings.XpPerDay, settings.Settings.XpIncomeCalculator));

    private static readonly (LegendaryEventTilePart Part, LegendaryEventTileParts Flag)[] TileBits =
        Enum.GetValues<LegendaryEventTilePart>()
            .Select(part => (part, Enum.Parse<LegendaryEventTileParts>(part.ToString())))
            .ToArray();

    /// <summary>The hidden tile parts in declaration order; a bit no part names is dropped.</summary>
    public static LegendaryEventTilePart[] ToTileList(LegendaryEventTileParts flags) =>
        TileBits.Where(bit => flags.HasFlag(bit.Flag)).Select(bit => bit.Part).ToArray();

    /// <summary>The listed tile parts as one bitmask (duplicates collapse).</summary>
    public static LegendaryEventTileParts ToTileFlags(IEnumerable<LegendaryEventTilePart> parts) =>
        parts.Aggregate(
            LegendaryEventTileParts.None,
            (flags, part) => flags | TileBits.Single(bit => bit.Part == part).Flag);

    private static readonly (UserPreference Preference, UserPreferences Flag)[] Bits =
    [
        (UserPreference.LegendaryEventShowPaidOptions, UserPreferences.LegendaryEventShowPaidOptions),
        (UserPreference.LegendaryEventSkipDailyAds, UserPreferences.LegendaryEventSkipDailyAds),
        (UserPreference.GuildRaidHideReadiness, UserPreferences.GuildRaidHideReadiness),
        (UserPreference.PlanRaidableOnly, UserPreferences.PlanRaidableOnly),
        (UserPreference.PlanCombineGoals, UserPreferences.PlanCombineGoals),
        (UserPreference.PlanFewerRaids, UserPreferences.PlanFewerRaids),
    ];

    /// <summary>The bitmask's preferences in declaration order; a bit no preference names is dropped.</summary>
    public static UserPreference[] ToList(UserPreferences flags) =>
        Bits.Where(bit => flags.HasFlag(bit.Flag)).Select(bit => bit.Preference).ToArray();

    /// <summary>The listed preferences as one bitmask (duplicates collapse).</summary>
    public static UserPreferences ToFlags(IEnumerable<UserPreference> preferences) =>
        preferences.Aggregate(
            UserPreferences.None,
            (flags, preference) => flags | Bits.Single(bit => bit.Preference == preference).Flag);

    // A row saved before this field existed (or any other missing/null/unsupported stored value) reads
    // as the default rather than leaking an invalid value to the client.
    private static XpBookRarity NormalizeXpBookRarity(string? xpBookRarity) =>
        Enum.TryParse<XpBookRarity>(xpBookRarity ?? UserSettingsData.DefaultXpBookRarity, out var rarity)
            && Enum.IsDefined(rarity)
            ? rarity
            : Enum.Parse<XpBookRarity>(UserSettingsData.DefaultXpBookRarity);
}
