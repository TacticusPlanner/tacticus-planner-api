using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.UserSettings;
using TacticusPlanner.Persistence;
using UserSettingsEntity = TacticusPlanner.Domain.UserSettings.UserSettings;

namespace TacticusPlanner.Api.Features.V1Import;

/// <summary>V1's Legendary Event "Unit tile view" checkboxes, as the account's tile parts: the parts V1 names
/// (<see cref="Mask"/>) and the ones of them that V1 hides (<see cref="Hidden"/>).</summary>
public sealed record V1UnitTileSettings(LegendaryEventTileParts Mask, LegendaryEventTileParts Hidden);

/// <summary>Reads V1 <c>viewPreferences.lreTileShow*</c> and writes them onto the account's hidden Legendary Event
/// tile parts during the <c>legendaryEventPlans</c> part of the V1 import. Only the parts V1 names change; every
/// other setting is kept.</summary>
public sealed partial class V1UnitTileSettingsImport(PlannerDbContext db, ILogger<V1UnitTileSettingsImport> logger)
{
    /// <summary>Each V1 key and the V2 tile part it shows. V1's <c>lreTileShowUnitBias</c> has no V2
    /// counterpart (V2 has no recommend-first/last bias) and is not read.</summary>
    internal static readonly (string V1Key, LegendaryEventTileParts Part)[] Keys =
    [
        ("lreTileShowUnitIcon", LegendaryEventTileParts.Portrait),
        ("lreTileShowUnitName", LegendaryEventTileParts.Name),
        ("lreTileShowUnitRarity", LegendaryEventTileParts.Rarity),
        ("lreTileShowUnitRank", LegendaryEventTileParts.Rank),
        ("lreTileShowUnitRankBackground", LegendaryEventTileParts.RankShading),
        ("lreTileShowUnitActiveAbility", LegendaryEventTileParts.ActiveAbility),
        ("lreTileShowUnitPassiveAbility", LegendaryEventTileParts.PassiveAbility),
        ("lreTileShowUnitHealTraits", LegendaryEventTileParts.SupportTraits),
        ("lreTileShowUnitRelic", LegendaryEventTileParts.Relic),
    ];

    /// <summary>The tile settings in V1 <c>viewPreferences</c>, or null when it names none. A key that is missing or
    /// not a boolean is left out of the mask, so the account keeps its own value for it. A tile shows its portrait
    /// or its name, so a V1 profile that hides both keeps the portrait.</summary>
    internal static V1UnitTileSettings? Read(JsonElement? viewPreferences)
    {
        if (viewPreferences is not { ValueKind: JsonValueKind.Object } element)
        {
            return null;
        }

        var mask = LegendaryEventTileParts.None;
        var hidden = LegendaryEventTileParts.None;
        foreach (var (key, part) in Keys)
        {
            if (!element.TryGetProperty(key, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                continue;
            }

            mask |= part;
            if (!value.GetBoolean())
            {
                hidden |= part;
            }
        }

        const LegendaryEventTileParts portraitAndName =
            LegendaryEventTileParts.Portrait | LegendaryEventTileParts.Name;
        if ((hidden & portraitAndName) == portraitAndName)
        {
            hidden &= ~LegendaryEventTileParts.Portrait;
        }

        return mask == LegendaryEventTileParts.None ? null : new V1UnitTileSettings(mask, hidden);
    }

    /// <summary>Writes <paramref name="tiles"/> onto the profile's hidden tile parts (creating its settings row when
    /// it has none) and bumps the settings revision. Best-effort: a concurrent settings write leaves the account's
    /// own values and is logged, never failing the Legendary Event part.</summary>
    public async Task<bool> ApplyAsync(ProfileId profileId, V1UnitTileSettings tiles, CancellationToken ct)
    {
        var settings = await db.UserSettings.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        if (settings is null)
        {
            settings = new UserSettingsEntity { Id = profileId };
            db.UserSettings.Add(settings);
        }

        var current = settings.Settings;
        settings.Settings = new UserSettingsData
        {
            DailyEnergy = current.DailyEnergy,
            XpBookRarity = current.XpBookRarity,
            // The legacy WatchAds folds into the bitmask, as on every settings write.
            Preferences = current.EffectivePreferences,
            LegendaryEventTileHidden = (current.LegendaryEventTileHidden & ~tiles.Mask) | tiles.Hidden,
            GuildRaidTokensGradient = current.GuildRaidTokensGradient,
            GuildRaidTokensFullSpendAt = current.GuildRaidTokensFullSpendAt,
            GuildRaidTokensWarnBelow = current.GuildRaidTokensWarnBelow,
        };

        // Same as the settings PUT: a nested owned-JSON change isn't always detected, so mark it Modified to bump
        // the revision.
        if (db.Entry(settings).State == EntityState.Unchanged)
        {
            db.Entry(settings).State = EntityState.Modified;
        }

        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception exception) when (exception is DbUpdateConcurrencyException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            LogApplyFailed(logger, exception, profileId.Value);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "V1 unit tile settings were not imported for profile {ProfileId}.")]
    private static partial void LogApplyFailed(ILogger logger, Exception exception, Guid profileId);
}
