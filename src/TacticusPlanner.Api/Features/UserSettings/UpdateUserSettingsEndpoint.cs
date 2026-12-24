using System.Text.Json.Serialization;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;
using RaidLocation = TacticusPlanner.Domain.UserSettings.RaidLocation;
using UserSettingsData = TacticusPlanner.Domain.UserSettings.UserSettingsData;
using UserSettingsEntity = TacticusPlanner.Domain.UserSettings.UserSettings;
using XpIncomeCalculator = TacticusPlanner.Domain.UserSettings.XpIncomeCalculator;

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

        var xpIncome = req.XpIncome ?? new XpIncome(settings.Settings.XpPerDay, settings.Settings.XpIncomeCalculator);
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
            ExcludedRaidLocations = req.ExcludedRaidLocations is null
                ? settings.Settings.ExcludedRaidLocations
                : UserSettingsData.ToStoredLocations(req.ExcludedRaidLocations),
            XpPerDay = xpIncome.XpPerDay,
            XpIncomeCalculator = xpIncome.Calculator,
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
/// <param name="ExcludedRaidLocations">The raid locations no plan may use (replaces the stored set; an empty list
/// allows every location). Null keeps the stored set, like <paramref name="Preferences"/>.</param>
/// <param name="XpIncome">The XP the player earns (replaces the typed amount and the calculator answers together).
/// Null keeps both, like <paramref name="Preferences"/>.</param>
public sealed record UpdateUserSettingsRequest(
    int DailyEnergy,
    [property: JsonRequired] XpBookRarity XpBookRarity,
    long Revision,
    UserPreference[]? Preferences = null,
    LegendaryEventTilePart[]? LegendaryEventTileHidden = null,
    RaidLocation[]? ExcludedRaidLocations = null,
    XpIncome? XpIncome = null);

public sealed class UpdateUserSettingsValidator : Validator<UpdateUserSettingsRequest>
{
    public UpdateUserSettingsValidator()
    {
        RuleFor(request => request.DailyEnergy)
            .Must(UserSettingsData.SupportedDailyEnergy.Contains)
            .WithMessage("Daily energy must be one of the supported planning tiers.");
        RuleForEach(request => request.ExcludedRaidLocations)
            .Must(location => Enum.IsDefined(location.Material) && Enum.IsDefined(location.CampaignType))
            .WithMessage("An excluded raid location must name a known material and campaign type.");
        RuleFor(request => request.XpIncome!.XpPerDay)
            .InclusiveBetween(0, UserSettingsData.MaxXpPerDay)
            .When(request => request.XpIncome is not null);
        RuleFor(request => request.XpIncome!.Calculator!)
            .SetValidator(new XpIncomeCalculatorValidator())
            .When(request => request.XpIncome?.Calculator is not null);
        RuleFor(request => request.Revision).GreaterThanOrEqualTo(0);
    }
}

public sealed class XpIncomeCalculatorValidator : AbstractValidator<XpIncomeCalculator>
{
    private const int MaxEnergyPerDay = 10_000;

    public XpIncomeCalculatorValidator()
    {
        RuleFor(answers => answers.ArenaLeague).IsInEnum();
        RuleFor(answers => answers.RaidClearRarity).IsInEnum();
        RuleFor(answers => answers.IncursionLevel).IsInEnum();
        RuleFor(answers => answers.ExtraRaidBosses).InclusiveBetween(0, XpIncomeCalculator.MaxExtraRaidBosses);
        RuleFor(answers => answers.RaidLoops).InclusiveBetween(0, XpIncomeCalculator.MaxRaidLoops);
        RuleFor(answers => answers.ExtraBossesAfterLoops).InclusiveBetween(0, XpIncomeCalculator.MaxExtraRaidBosses);
        RuleFor(answers => answers.EliteEnergyPerDay).InclusiveBetween(0, MaxEnergyPerDay);
        RuleFor(answers => answers.NonEliteEnergyPerDay).InclusiveBetween(0, MaxEnergyPerDay);
        RuleFor(answers => answers.CrusadeBooksPerWeek).InclusiveBetween(0, XpIncomeCalculator.MaxCrusadeBooksPerWeek);
        RuleFor(answers => answers.OtherXpPerWeek).InclusiveBetween(0, UserSettingsData.MaxXpPerDay);
    }
}
