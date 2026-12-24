using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.UserSettings;
using TacticusPlanner.Persistence;
using UserSettingsEntity = TacticusPlanner.Domain.UserSettings.UserSettings;

namespace TacticusPlanner.Api.Features.V1Import;

/// <summary>Distinguishes a profile with no saved V1 daily energy from one whose value cannot be read; the import
/// reports those as Skipped and Failed.</summary>
/// <param name="DailyEnergy">V1's daily energy as V1 stored it, before it is matched to a V2 tier.</param>
public sealed record V1PlanningSettingsImportData(bool IsPresent, double? DailyEnergy)
{
    public static V1PlanningSettingsImportData Missing() => new(false, null);

    public static V1PlanningSettingsImportData Invalid() => new(true, null);

    public static V1PlanningSettingsImportData Valid(double dailyEnergy) => new(true, dailyEnergy);
}

/// <summary>The <c>planningSettings</c> part of the V1 import: V1 <c>dailyRaidsPreferences.dailyEnergy</c> onto the
/// account's daily energy, keeping every other setting.</summary>
public sealed class V1PlanningSettingsImport(PlannerDbContext db)
{
    /// <summary>Reads V1 <c>dailyRaidsPreferences</c>. No blob, or one without a daily energy, is missing; a daily
    /// energy that is not a positive number is invalid.</summary>
    internal static V1PlanningSettingsImportData Read(JsonElement? dailyRaidsPreferences)
    {
        if (dailyRaidsPreferences is not { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } preferences)
            return V1PlanningSettingsImportData.Missing();
        if (preferences.ValueKind != JsonValueKind.Object)
            return V1PlanningSettingsImportData.Invalid();
        if (!preferences.TryGetProperty("dailyEnergy", out var energy) || energy.ValueKind == JsonValueKind.Null)
            return V1PlanningSettingsImportData.Missing();

        return energy.ValueKind == JsonValueKind.Number && energy.TryGetDouble(out var value) && value > 0
            ? V1PlanningSettingsImportData.Valid(value)
            : V1PlanningSettingsImportData.Invalid();
    }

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
        settings.Settings.DailyEnergy = tier;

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

        return tier == v1Energy
            ? new ImportPartResult(ImportPartStatus.Imported, null, null)
            : new ImportPartResult(
                ImportPartStatus.Imported, "daily_energy_adjusted", "The V1 daily energy was changed to the closest supported amount.");
    }
}
