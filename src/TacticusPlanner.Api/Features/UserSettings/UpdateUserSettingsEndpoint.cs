using System.Text.Json.Serialization;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;
using UserSettingsData = TacticusPlanner.Domain.UserSettings.UserSettingsData;
using UserSettingsEntity = TacticusPlanner.Domain.UserSettings.UserSettings;

namespace TacticusPlanner.Api.Features.UserSettings;

public sealed class UpdateUserSettingsEndpoint
    : Endpoint<UpdateUserSettingsRequest, UserSettingsResponse>
{
    public override void Configure()
    {
        Put("settings");
        Summary(summary => summary.Summary = "Updates the current profile's user settings.");
    }

    public override async Task HandleAsync(UpdateUserSettingsRequest req, CancellationToken ct)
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
            if (req.Revision != 0)
            {
                await SendConflictAsync(db, profileIdValue, ct);
                return;
            }

            settings = new UserSettingsEntity { Id = profileIdValue };
            db.UserSettings.Add(settings);
        }
        else if (settings.Revision != req.Revision)
        {
            await SendConflictAsync(db, profileIdValue, ct);
            return;
        }

        settings.Settings = new UserSettingsData
        {
            DailyEnergy = req.DailyEnergy,
            XpBookRarity = req.XpBookRarity.ToString(),
            // The legacy WatchAds folds into the bitmask on this first write and is cleared.
            Preferences = req.Preferences is null
                ? settings.Settings.EffectivePreferences
                : UserSettingsResponse.ToFlags(req.Preferences),
            LegendaryEventTileHidden = req.LegendaryEventTileHidden is null
                ? settings.Settings.LegendaryEventTileHidden
                : UserSettingsResponse.ToTileFlags(req.LegendaryEventTileHidden),
            GuildRaidTokensGradient = req.GuildRaidTokens is { } tokens
                ? tokens.ColourBy == GuildRaidTokensColourBy.Gradient
                : settings.Settings.GuildRaidTokensGradient,
            GuildRaidTokensFullSpendAt = req.GuildRaidTokens is null
                ? settings.Settings.GuildRaidTokensFullSpendAt
                : req.GuildRaidTokens.FullSpendAt,
            GuildRaidTokensWarnBelow = req.GuildRaidTokens is null
                ? settings.Settings.GuildRaidTokensWarnBelow
                : req.GuildRaidTokens.WarnBelow,
        };

        // A nested owned-JSON property mutation isn't always picked up by snapshot change detection on
        // its owning entity — force Modified explicitly so EntityMetadataInterceptor reliably bumps
        // Revision/UpdatedAt (and so an unchanged-value PUT still counts as a real update).
        if (db.Entry(settings).State == EntityState.Unchanged)
        {
            db.Entry(settings).State = EntityState.Modified;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await SendConflictAsync(db, profileIdValue, ct);
            return;
        }

        await Send.OkAsync(UserSettingsResponse.From(settings), ct);
    }

    /// <summary>409 <c>concurrency</c> with the settings re-read after the failed write, in the read shape (a
    /// missing row reads as the defaults at revision 0).</summary>
    private async Task SendConflictAsync(PlannerDbContext db, ProfileId profileId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var current = await db.UserSettings.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == profileId, ct)
            ?? new UserSettingsEntity { Id = profileId };
        await this.SendConflictAsync(
            ApiProblems.Concurrency, "User settings changed on another device. Refresh and try again.",
            UserSettingsResponse.From(current), ct);
    }
}

/// <param name="Preferences">The account preferences that are on (replaces the stored set). Null keeps the
/// stored preferences, so a client that predates the field doesn't reset them.</param>
/// <param name="LegendaryEventTileHidden">The Legendary Event unit tile parts to hide (replaces the stored set).
/// Null keeps the stored set, like <paramref name="Preferences"/>.</param>
/// <param name="GuildRaidTokens">The player's own Tokens page view (replaces the stored one). Null keeps it, like
/// <paramref name="Preferences"/>.</param>
public sealed record UpdateUserSettingsRequest(
    int DailyEnergy,
    [property: JsonRequired] XpBookRarity XpBookRarity,
    long Revision,
    UserPreference[]? Preferences = null,
    LegendaryEventTilePart[]? LegendaryEventTileHidden = null,
    GuildRaidTokensView? GuildRaidTokens = null);

public sealed class UpdateUserSettingsValidator : Validator<UpdateUserSettingsRequest>
{
    public UpdateUserSettingsValidator()
    {
        RuleFor(request => request.DailyEnergy)
            .Must(UserSettingsData.SupportedDailyEnergy.Contains)
            .WithMessage("Daily energy must be one of the supported planning tiers.");
        RuleFor(request => request.Revision).GreaterThanOrEqualTo(0);
        RuleFor(request => request.GuildRaidTokens!)
            .Must(tokens => tokens.FullSpendAt is null == tokens.WarnBelow is null)
            .WithMessage("Set both Tokens bands, or neither to use the guild's.")
            .Must(tokens => tokens.FullSpendAt is null
                || (tokens.WarnBelow >= 0 && tokens.WarnBelow <= tokens.FullSpendAt
                    && tokens.FullSpendAt <= GuildRaidTokensView.MaxBand))
            .WithMessage($"The Tokens bands need 0 ≤ Warn below ≤ Full spend at ≤ {GuildRaidTokensView.MaxBand}.")
            .When(request => request.GuildRaidTokens is not null);
    }
}
