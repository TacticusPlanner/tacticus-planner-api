using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.UserSettings;
using TacticusPlanner.Persistence;
using UserSettingsEntity = TacticusPlanner.Domain.UserSettings.UserSettings;

namespace TacticusPlanner.Api.Features.V1Import;

/// <summary>The V1 raid settings the import carries over. Distinguishes a profile with none saved from one whose
/// values cannot be read; the import reports those as Skipped and Failed. A null value was not saved in V1, so the
/// account keeps its own.</summary>
/// <param name="DailyEnergy">V1's daily energy as V1 stored it, before it is matched to a V2 tier.</param>
/// <param name="CombineGoals">V1's farm order "By total materials" (false: "By goals priority").</param>
/// <param name="Locations">V1's location strategy.</param>
/// <param name="XpIncome">V1's XP income; null when the player never set it.</param>
public sealed record V1PlanningSettingsImportData(
    bool IsPresent, double? DailyEnergy, bool? CombineGoals = null, V1LocationStrategy? Locations = null,
    V1XpIncome? XpIncome = null)
{
    public static V1PlanningSettingsImportData Missing() => new(false, null);

    public static V1PlanningSettingsImportData Invalid() => new(true, null);

    public static V1PlanningSettingsImportData Valid(
        double dailyEnergy, bool? combineGoals = null, V1LocationStrategy? locations = null, V1XpIncome? xpIncome = null) =>
        new(true, dailyEnergy, combineGoals, locations, xpIncome);
}

/// <param name="FewerRaids">V1's "Least energy, fewest raid tickets".</param>
/// <param name="AllLocations">V1's "All locations", which V2 doesn't offer.</param>
/// <param name="Excluded">What V1's "Custom" matrix leaves out; empty for every other strategy.</param>
/// <param name="Custom">V1's "Custom", which raids every allowed location; V2 raids the cheapest of them.</param>
public sealed record V1LocationStrategy(
    bool FewerRaids, bool AllLocations, IReadOnlyList<RaidLocation> Excluded, bool Custom = false);

/// <summary>The <c>planningSettings</c> part of the V1 import: V1 <c>dailyRaidsPreferences</c> (daily energy, farm
/// order and location strategy) and <c>xpIncome</c> onto the account's planning settings, keeping every other setting.</summary>
public sealed class V1PlanningSettingsImport(PlannerDbContext db)
{
    /// <summary>Reads V1 <c>dailyRaidsPreferences</c> and <c>xpIncome</c>. No raid preferences, or ones without a daily
    /// energy, are missing; a daily energy that is not a positive number is invalid.</summary>
    internal static V1PlanningSettingsImportData Read(
        JsonElement? dailyRaidsPreferences, JsonElement? xpIncome = null)
    {
        if (dailyRaidsPreferences is not { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } preferences)
            return V1PlanningSettingsImportData.Missing();
        if (preferences.ValueKind != JsonValueKind.Object)
            return V1PlanningSettingsImportData.Invalid();
        if (!preferences.TryGetProperty("dailyEnergy", out var energy) || energy.ValueKind == JsonValueKind.Null)
            return V1PlanningSettingsImportData.Missing();

        return energy.ValueKind == JsonValueKind.Number && energy.TryGetDouble(out var value) && value > 0
            ? V1PlanningSettingsImportData.Valid(
                value, ReadCombineGoals(preferences), ReadLocations(preferences), V1XpIncomeReader.Read(xpIncome))
            : V1PlanningSettingsImportData.Invalid();
    }

    /// <summary>V1 <c>farmPreferences.order</c>: 0 by goals priority, 1 by total materials.</summary>
    private static bool? ReadCombineGoals(JsonElement preferences) =>
        preferences.TryGetProperty("farmPreferences", out var farm) && farm.ValueKind == JsonValueKind.Object
            ? ReadInt(farm, "order") switch
            {
                0 => false,
                1 => true,
                _ => null,
            }
            : null;

    /// <summary>V1 <c>farmStrategy</c>: 0 least energy, 1 least time (V1 no longer offers it), 2 all
    /// locations, 3 custom, 4 least energy with the fewest raid tickets.</summary>
    private static V1LocationStrategy? ReadLocations(JsonElement preferences) =>
        ReadInt(preferences, "farmStrategy") switch
        {
            0 or 1 => new V1LocationStrategy(false, false, []),
            2 => new V1LocationStrategy(false, true, []),
            3 => new V1LocationStrategy(false, false, ReadExcluded(preferences), Custom: true),
            4 => new V1LocationStrategy(true, false, []),
            _ => null,
        };

    /// <summary>The cells V1's <c>customSettings</c> leaves out. V1 keys a row by the rarity's number or
    /// <c>Shard</c> and lists the campaign types it allows; a row it doesn't have allows every type. Its
    /// <c>Mythic Shard</c> row is skipped: no V2 plan farms Mythic shards in campaigns.</summary>
    private static RaidLocation[] ReadExcluded(JsonElement preferences)
    {
        if (!preferences.TryGetProperty("customSettings", out var rows) || rows.ValueKind != JsonValueKind.Object)
            return [];

        var excluded = new List<RaidLocation>();
        foreach (var material in Enum.GetValues<RaidMaterial>())
        {
            var key = material == RaidMaterial.Shard ? "Shard" : ((int)material).ToString(CultureInfo.InvariantCulture);
            if (!rows.TryGetProperty(key, out var row) || row.ValueKind != JsonValueKind.Array)
                continue;
            var allowed = row.EnumerateArray()
                .Where(type => type.ValueKind == JsonValueKind.String)
                .Select(type => type.GetString())
                .ToHashSet();
            excluded.AddRange(Enum.GetValues<RaidCampaignType>()
                .Where(type => !allowed.Contains(type.ToString()))
                .Select(type => new RaidLocation(material, type)));
        }

        return [.. excluded];
    }

    private static int? ReadInt(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var number)
            ? number
            : null;

    /// <summary>The supported tier closest to a V1 value (the lower one on a tie). V1 profiles still hold amounts
    /// from older V1 tiers, such as 338.</summary>
    internal static int NearestTier(double dailyEnergy) =>
        UserSettingsData.SupportedDailyEnergy.Order().MinBy(tier => Math.Abs(tier - dailyEnergy));

    public async Task<ImportPartResult> ImportAsync(
        ProfileId profileId, V1PlanningSettingsImportData source, CancellationToken ct)
    {
        if (!source.IsPresent)
        {
            return new ImportPartResult(
                ImportPartStatus.Skipped, "missing_planning_settings", "The V1 profile has no saved daily energy.");
        }

        if (source.DailyEnergy is not { } v1Energy)
        {
            return new ImportPartResult(
                ImportPartStatus.Failed, "invalid_planning_settings", "The V1 daily energy is invalid.");
        }

        var settings = await db.UserSettings.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        if (settings is null)
        {
            settings = new UserSettingsEntity { Id = profileId };
            db.UserSettings.Add(settings);
        }

        var tier = NearestTier(v1Energy);
        settings.Settings.FoldLegacy();
        settings.Settings.DailyEnergy = tier;
        if (source.CombineGoals is { } combineGoals)
            SetPreference(settings.Settings, UserPreferences.PlanCombineGoals, combineGoals);
        if (source.Locations is { } locations)
        {
            SetPreference(settings.Settings, UserPreferences.PlanFewerRaids, locations.FewerRaids);
            settings.Settings.ExcludedRaidLocations = UserSettingsData.ToStoredLocations(locations.Excluded);
        }

        if (source.XpIncome is { } xpIncome)
        {
            // With neither, V1 only says which book to count in.
            if (xpIncome is not { XpPerDay: null, Calculator: null })
                settings.Settings.XpPerDay = xpIncome.XpPerDay;
            settings.Settings.XpIncomeCalculator = xpIncome.Calculator ?? settings.Settings.XpIncomeCalculator;
            settings.Settings.XpBookRarity = xpIncome.BookRarity;
        }

        // Same as the settings PUT: a nested owned-JSON change isn't always detected, so mark it Modified to bump
        // the revision.
        if (db.Entry(settings).State == EntityState.Unchanged)
            db.Entry(settings).State = EntityState.Modified;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return new ImportPartResult(
                ImportPartStatus.Failed, "planning_settings_conflict", "Planning settings changed during import. Try again.");
        }

        if (source.Locations is { AllLocations: true })
        {
            return new ImportPartResult(
                ImportPartStatus.Imported, "all_locations_not_supported",
                "The V1 strategy All locations isn't available, so plans use the locations with the least energy.");
        }

        if (source.Locations is { Custom: true })
        {
            return new ImportPartResult(
                ImportPartStatus.Imported, "custom_uses_least_energy",
                "V1's Custom strategy raids every allowed location; plans here use the allowed locations with the least energy.");
        }

        return tier == v1Energy
            ? new ImportPartResult(ImportPartStatus.Imported, null, null)
            : new ImportPartResult(
                ImportPartStatus.Imported, "daily_energy_adjusted", "The V1 daily energy was changed to the closest supported amount.");
    }

    private static void SetPreference(UserSettingsData settings, UserPreferences flag, bool on) =>
        settings.Preferences = on ? settings.Preferences | flag : settings.Preferences & ~flag;
}
