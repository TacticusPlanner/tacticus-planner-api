using System.Text.Json.Serialization;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Refit;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.CurrentUser;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Api.Features.PlayerData;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;
using TacticusPlanner.Persistence.Encryption;
using TacticusIntegrationEntity = TacticusPlanner.Domain.Profiles.TacticusIntegration;

namespace TacticusPlanner.Api.Features.V1Import;

public sealed class ImportV1ProfileEndpoint : Endpoint<ImportV1ProfileRequest, ImportV1ProfileResponse>
{
    public override void Configure()
    {
        Post("account/v1-import");
        Options(builder => builder.WithMetadata(UpstreamRateLimit.Slow));
        Summary(summary =>
        {
            summary.Summary = "Selectively imports integration data, progress, and goals from V1.";
            summary.Description = "V1 credentials are used once and never persisted. After profile retrieval, "
                + "each selected part is applied independently and reports Imported, Skipped, or Failed. "
                + "Goals are created directly by this operation, in V1 priority order — the response carries "
                + "one outcome per source V1 goal (created, skipped, or failed), one per linked unit when a "
                + "pre-farm goal fans out, plus one per automatically "
                + "added prerequisite. The goals part is refused (no goals created) when the account has no "
                + "player data snapshot. The legendaryEventPlans part creates one Legendary Event plan per V1 event "
                + "(never touching a plan that already has teams) and reports one outcome per V1 event in "
                + "legendaryEventOutcomes; it also copies V1's Legendary Event unit tile view onto the account's "
                + "legendaryEventTileHidden setting. The rosterSnapshots part rebuilds V1 roster snapshots and stores the live ones "
                + "as V1Import personal snapshots, newest first within the manual limit, skipping ones an earlier run "
                + "imported; it reports one outcome per V1 snapshot in rosterSnapshotOutcomes. The teams part imports V1 "
                + "teams2 as personal teams, after the existing ones and within the team limit, keeping each team as V1 "
                + "had it even when it breaks a team rule; it skips teams an earlier run imported (even renamed ones) and "
                + "names already taken, and reports one outcome per V1 team in teamOutcomes. The planningSettings part "
                + "sets the account's daily energy (or the closest supported amount), raid order and raid locations to V1's.";
            summary.Response(StatusCodes.Status429TooManyRequests, UpstreamRateLimit.ResponseDescription);
        });
    }

    public override async Task HandleAsync(ImportV1ProfileRequest req, CancellationToken ct)
    {
        var profileId = ProcessorState<CurrentUserState>().ProfileId;
        if (profileId is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var client = Resolve<ITacticusV1Client>();
        var accessToken = await client.LoginAsync(req.Username!.Trim(), req.Password!, ct);
        if (accessToken is null)
        {
            AddError(request => request.Password, "The V1 username or password is invalid.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var v1 = await client.GetProfileAsync(accessToken, ct);
        if (v1 is null)
        {
            AddError(request => request.Username, "The V1 profile could not be retrieved.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var selection = req.Import!;
        var userId = selection.TacticusUserId
            ? await ImportUserIdAsync(profileId.Value, v1.TacticusUserId, ct)
            : ImportPartResult.NotSelected();
        var personalKey = selection.PersonalTacticusApiKey
            ? await ImportPersonalKeyAsync(profileId.Value, v1.TacticusApiKey, ct)
            : new PersonalKeyImportResult(ImportPartResult.NotSelected(), null, 0);
        var guild = selection.GuildApiToken
            ? await ImportGuildAsync(profileId.Value, v1.GuildApiKey, ct)
            : ImportPartResult.NotSelected();
        var onslaughtProgress = selection.OnslaughtProgress
            ? await ImportOnslaughtProgressAsync(profileId.Value, v1.OnslaughtProgress, ct)
            : ImportPartResult.NotSelected();
        var campaignEventProgress = selection.CampaignEventProgress
            ? await ImportCampaignEventProgressAsync(profileId.Value, v1.CampaignEventProgress, ct)
            : ImportPartResult.NotSelected();

        // Goals refuse without a player-data snapshot (every starting point and already-reached check needs
        // live data), and the Legendary Event import reads each event's current run from it. On a brand-new
        // account that snapshot would otherwise not exist until whatever later request happens to sync it —
        // near-guaranteeing a goals refusal and run-1 depths on a first import. Sync it here, once, before
        // either part runs.
        if (selection.Goals || selection.LegendaryEventPlans)
            await EnsurePlayerDataSyncedAsync(profileId.Value, ct);

        var legendaryEvents = selection.LegendaryEventPlans
            ? await Resolve<V1LegendaryEventImportService>().ImportAsync(profileId.Value, v1.LegendaryEvents, ct)
            : new V1LegendaryEventImportResult(ImportPartResult.NotSelected(), []);

        // V1's Unit tile view goes with the Legendary Event part: it is how those teams' units are shown.
        if (selection.LegendaryEventPlans && v1.LegendaryEventUnitTiles is { } unitTiles)
            await Resolve<V1UnitTileSettingsImport>().ApplyAsync(profileId.Value, unitTiles, ct);

        V1GoalImportResult goalResult;
        ImportPartResult goals;
        if (!selection.Goals)
        {
            goalResult = new V1GoalImportResult([], Refused: false);
            goals = ImportPartResult.NotSelected();
        }
        else
        {
            goalResult = await Resolve<V1GoalImportService>().ImportAsync(
                profileId.Value, v1.Goals, selection.AutomaticPrerequisites, ct);
            goals = goalResult.Refused
                ? new ImportPartResult(ImportPartStatus.Failed, "player_data_required", "Player data must be synced before goals can be imported.")
                : new ImportPartResult(ImportPartStatus.Imported, null, null);
        }

        var rosterSnapshots = selection.RosterSnapshots
            ? await Resolve<V1RosterSnapshotImportService>().ImportAsync(profileId.Value, v1.RosterSnapshots, ct)
            : new V1RosterSnapshotImportResult(ImportPartResult.NotSelected(), []);

        var teams = selection.Teams
            ? await Resolve<V1TeamImportService>().ImportAsync(profileId.Value, v1.Teams, ct)
            : new V1TeamImportResult(ImportPartResult.NotSelected(), []);

        var planningSettings = selection.PlanningSettings
            ? await Resolve<V1PlanningSettingsImport>().ImportAsync(profileId.Value, v1.PlanningSettings, ct)
            : ImportPartResult.NotSelected();

        await Send.OkAsync(new ImportV1ProfileResponse(
            userId,
            personalKey.Part,
            guild,
            onslaughtProgress,
            campaignEventProgress,
            goals,
            goalResult.Outcomes
        )
        {
            LegendaryEventPlans = legendaryEvents.Part,
            LegendaryEventOutcomes = legendaryEvents.Outcomes,
            RosterSnapshots = rosterSnapshots.Part,
            RosterSnapshotOutcomes = rosterSnapshots.Outcomes,
            Teams = teams.Part,
            TeamOutcomes = teams.Outcomes,
            PlanningSettings = planningSettings,
            ImportProjectId = goalResult.ProjectId,
            ProfileId = profileId.Value.Value,
            PlayerName = personalKey.PlayerName,
            PowerLevel = personalKey.PowerLevel,
            TacticusApiKeyMasked = personalKey.Part.Status == ImportPartStatus.Imported
                ? SecretMasker.Mask(v1.TacticusApiKey)
                : null,
            TacticusUserIdMasked = userId.Status == ImportPartStatus.Imported
                ? SecretMasker.Mask(v1.TacticusUserId)
                : null,
            SuggestedDisplayName = await GetDisplayNameSuggestionAsync(profileId.Value, req.Username!.Trim(), ct),
        }, ct);
    }

    /// <summary>The V1 login only proposes a name (it can be email-like): returned for the client to prefill,
    /// never stored, never confirmed, and omitted once the user has confirmed their own name.</summary>
    private async Task<string?> GetDisplayNameSuggestionAsync(ProfileId profileId, string username, CancellationToken ct)
    {
        var confirmed = await Resolve<PlannerDbContext>().Profiles
            .AnyAsync(entity => entity.Id == profileId && entity.DisplayName != "", ct);
        return confirmed || string.IsNullOrWhiteSpace(username) ? null : username;
    }

    /// <summary>No-ops when a snapshot already exists (the common case on a re-import) or when no
    /// Tacticus API key is available to sync with — goals import then refuses on its own terms
    /// with <c>player_data_required</c>, and Legendary Event depths land on run 1, exactly as if this call were
    /// never made.</summary>
    private async Task EnsurePlayerDataSyncedAsync(ProfileId profileId, CancellationToken ct)
    {
        var db = Resolve<PlannerDbContext>();
        var hasSnapshot = await db.PlayerDataSnapshots.AsNoTracking()
            .AnyAsync(entity => entity.Id == profileId, ct);
        if (hasSnapshot)
        {
            return;
        }

        var apiKey = await db.TacticusIntegrations
            .Where(entity => entity.Id == profileId)
            .Select(entity => entity.TacticusApiKey)
            .FirstOrDefaultAsync(ct);
        if (apiKey is null)
        {
            return;
        }

        try
        {
            var result = await Resolve<PlayerDataSyncService>().SyncAsync(profileId, apiKey, ct);
            if (PlayerDataSyncEvents.For(result, ConnectionSource.V1Import) is { } syncEvent)
                Resolve<ProductEventReporter>().Report(profileId, syncEvent);
        }
        catch (Exception exception) when (exception is ApiExceptionBase or HttpRequestException)
        {
            // Best-effort, as documented above: the Tacticus API being unreachable here just leaves
            // goals refusing with player_data_required (and LRE depths on run 1), same as before this sync existed.
        }
    }

    private async Task<ImportPartResult> ImportUserIdAsync(ProfileId profileId, string? value, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new ImportPartResult(ImportPartStatus.Skipped, "missing_tacticus_user_id", "The V1 profile has no Tacticus User ID.");
        }

        // Same normalization, hashing and guild-link handling as PUT account/tacticus-integration.
        if (TacticusUserIdAssignment.Normalize(value) is not { } tacticusUserId)
        {
            return new ImportPartResult(ImportPartStatus.Failed, "invalid_tacticus_user_id", "The V1 Tacticus User ID is not a GUID.");
        }

        var db = Resolve<PlannerDbContext>();
        var profile = await db.Profiles.FirstAsync(entity => entity.Id == profileId, ct);
        await TacticusUserIdAssignment.AssignAsync(db, Resolve<IColumnHashService>(), profile, tacticusUserId, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            return new ImportPartResult(ImportPartStatus.Imported, null, null);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return new ImportPartResult(ImportPartStatus.Failed, "tacticus_user_id_conflict", "The imported Tacticus User ID is already linked to another profile.");
        }
    }

    private async Task<PersonalKeyImportResult> ImportPersonalKeyAsync(
        ProfileId profileId,
        string? value,
        CancellationToken ct
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new PersonalKeyImportResult(
                new ImportPartResult(ImportPartStatus.Skipped, "missing_personal_api_key", "The V1 profile has no personal Tacticus API key."),
                null,
                0
            );
        }

        var validation = await Resolve<TacticusApiKeyValidator>().ValidateAsync(value, ct);
        var db = Resolve<PlannerDbContext>();
        var integration = await db.TacticusIntegrations.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        var hadKey = integration?.TacticusApiKey is not null;
        var reporter = Resolve<ProductEventReporter>();
        if (validation.Player is not { } player)
        {
            reporter.Report(
                profileId,
                new TacticusAccountConnected(
                    ConnectionSource.V1Import, ConnectionOutcome.Rejected, !hadKey, validation.RejectionReason));
            if (validation.UpstreamFailure is { } upstreamFailure)
                throw upstreamFailure;
            return new PersonalKeyImportResult(
                new ImportPartResult(ImportPartStatus.Failed, "personal_api_key_invalid", "The imported personal API key could not be validated."),
                null,
                0
            );
        }

        if (integration is null)
        {
            integration = new TacticusIntegrationEntity { Id = profileId };
            db.TacticusIntegrations.Add(integration);
        }
        var now = Resolve<TimeProvider>().GetUtcNow();
        integration.TacticusApiKey = value;
        integration.TacticusSyncLastAttemptedAt = now;
        integration.TacticusSyncLastSucceededAt = now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return new PersonalKeyImportResult(
                new ImportPartResult(ImportPartStatus.Failed, "personal_api_key_not_saved", "The personal API key could not be saved."),
                null,
                0
            );
        }

        var events = new List<ProductEvent>
        {
            new TacticusAccountConnected(ConnectionSource.V1Import, ConnectionOutcome.Ok, !hadKey),
        };
        if (!hadKey && await db.Profiles.AnyAsync(
                entity => entity.Id == profileId && entity.DisplayName != GetCurrentUserEndpoint.NoDisplayName, ct))
        {
            events.Add(new AccountSetupCompleted(SetupStep.TacticusKey));
        }
        reporter.Report(profileId, events);

        return new PersonalKeyImportResult(
            new ImportPartResult(ImportPartStatus.Imported, null, null),
            player.Name,
            player.PowerLevel
        );
    }

    private async Task<ImportPartResult> ImportGuildAsync(ProfileId profileId, string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ImportPartResult(ImportPartStatus.Skipped, "missing_guild_api_token", "The V1 profile has no guild API token.");
        }

        var db = Resolve<PlannerDbContext>();
        var userId = await db.Profiles.Where(entity => entity.Id == profileId).Select(entity => entity.TacticusUserId).FirstAsync(ct);
        if (userId is null)
        {
            return new ImportPartResult(ImportPartStatus.Failed, "missing_tacticus_user_id", "A Tacticus User ID is required before guild registration.");
        }

        var result = await Resolve<GuildSyncService>()
            .SynchronizeAsync(profileId, userId.Value, token, persistToken: true, persistTokenOnlyIfNew: true, ct: ct);
        if (result is GuildSyncResult.Success success)
        {
            return success.WasCreated
                ? new ImportPartResult(ImportPartStatus.Imported, null, null)
                : new ImportPartResult(ImportPartStatus.Skipped, "guild_already_registered", "The guild is already registered.");
        }

        var failure = GetGuildFailure(result);
        return new ImportPartResult(ImportPartStatus.Failed, failure.Code, failure.Message);
    }

    private async Task<ImportPartResult> ImportOnslaughtProgressAsync(
        ProfileId profileId,
        V1OnslaughtImportData source,
        CancellationToken ct)
    {
        if (!source.IsPresent)
        {
            return new ImportPartResult(
                ImportPartStatus.Skipped,
                "missing_onslaught_progress",
                "The V1 profile has no Onslaught progress."
            );
        }

        if (source.Progress is null)
        {
            return new ImportPartResult(
                ImportPartStatus.Failed,
                "invalid_onslaught_progress",
                "The V1 Onslaught progress is incomplete or invalid."
            );
        }

        var db = Resolve<PlannerDbContext>();
        var overrides = await db.PlayerDataOverrides.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        if (overrides is null)
        {
            overrides = new PlayerDataOverride { Id = profileId };
            db.PlayerDataOverrides.Add(overrides);
        }

        overrides.OnslaughtProgressOverrides =
        [
            ToOnslaughtRecord("Imperial", source.Progress.Imperial),
            ToOnslaughtRecord("Xenos", source.Progress.Xenos),
            ToOnslaughtRecord("Chaos", source.Progress.Chaos),
        ];
        if (db.Entry(overrides).State != EntityState.Added)
        {
            // Replacing only a JSON-owned collection does not reliably mark its owner Modified.
            db.Entry(overrides).State = EntityState.Modified;
        }

        try
        {
            await db.SaveChangesAsync(ct);
            return new ImportPartResult(ImportPartStatus.Imported, null, null);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return new ImportPartResult(
                ImportPartStatus.Failed,
                "onslaught_progress_conflict",
                "Onslaught progress changed during import. Try again."
            );
        }
    }

    private static OnslaughtProgressOverrideRecord ToOnslaughtRecord(
        string alliance,
        V1OnslaughtAllianceProgress source) => new()
        {
            Alliance = alliance,
            Sector = source.Sector,
            Tier = source.Tier,
        };

    private async Task<ImportPartResult> ImportCampaignEventProgressAsync(
        ProfileId profileId,
        V1CampaignEventProgressImportData source,
        CancellationToken ct)
    {
        if (!source.IsPresent)
        {
            return new ImportPartResult(
                ImportPartStatus.Skipped,
                "missing_campaign_event_progress",
                "The V1 profile has no regular campaign-event progress to import.");
        }

        if (source.Progress is null)
        {
            return new ImportPartResult(
                ImportPartStatus.Failed,
                "invalid_campaign_event_progress",
                "The V1 campaign-event progress is invalid.");
        }

        var db = Resolve<PlannerDbContext>();
        var overrides = await db.PlayerDataOverrides.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        if (overrides is null)
        {
            overrides = new PlayerDataOverride { Id = profileId };
            db.PlayerDataOverrides.Add(overrides);
        }

        foreach (var imported in source.Progress)
        {
            var existing = overrides.CampaignEventProgressOverrides.FirstOrDefault(item =>
                item.CampaignGroupId.Value == imported.CampaignGroupId
                && item.Type == imported.Type);
            if (existing is null)
            {
                overrides.CampaignEventProgressOverrides.Add(new CampaignEventProgressOverrideRecord
                {
                    CampaignGroupId = CampaignId.From(imported.CampaignGroupId),
                    Type = imported.Type,
                    CompletedBattleCount = imported.CompletedBattleCount,
                });
            }
            else
            {
                existing.CompletedBattleCount = imported.CompletedBattleCount;
            }
        }

        if (db.Entry(overrides).State != EntityState.Added)
        {
            db.Entry(overrides).State = EntityState.Modified;
        }

        try
        {
            await db.SaveChangesAsync(ct);
            return new ImportPartResult(
                ImportPartStatus.Imported,
                "challenge_progress_not_imported",
                "Regular event progress was imported. V1 challenge counts were not imported because exact battles are unknown.");
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return new ImportPartResult(
                ImportPartStatus.Failed,
                "campaign_event_progress_conflict",
                "Campaign-event progress changed during import. Try again.");
        }
    }

    // Stable, API-contract codes — must not be replaced with result.GetType().Name, which would tie the
    // public response shape to internal GuildSyncResult record names and break silently on a rename.
    private static (string Code, string Message) GetGuildFailure(GuildSyncResult result) => result switch
    {
        GuildSyncResult.InvalidRequest value => ("guild_invalid_request", value.Message),
        GuildSyncResult.UpstreamRejected value => ("guild_upstream_rejected", value.Message),
        GuildSyncResult.UpstreamUnavailable value => ("guild_upstream_unavailable", value.Message),
        GuildSyncResult.InvalidUpstreamData value => ("guild_invalid_upstream_data", value.Message),
        GuildSyncResult.CallerNotAuthorized value => ("guild_caller_not_authorized", value.Message),
        GuildSyncResult.Conflict value => ("guild_conflict", value.Message),
        GuildSyncResult.VerificationRequired value => ("guild_verification_required", value.Message),
        _ => ("guild_registration_failed", "Guild registration failed."),
    };

    private sealed record PersonalKeyImportResult(
        ImportPartResult Part,
        string? PlayerName,
        int PowerLevel
    );
}

public sealed record ImportV1Selection(
    bool PersonalTacticusApiKey,
    bool TacticusUserId,
    bool GuildApiToken,
    bool Goals,
    bool OnslaughtProgress,
    bool CampaignEventProgress,
    // Automatic prerequisite synthesis (Unlock/Ascension/Level) for imported goals — same rules and
    // minimum targets the manual create-goal flow applies (rewrite-v1-goal-import). Defaults on, matching
    // the manual flow's own default.
    bool AutomaticPrerequisites = true,
    // V1 Legendary Event teams and notes (leTeams / leProgress). Off unless asked for.
    bool LegendaryEventPlans = false,
    // V1 roster snapshots (rosterSnapshots), stored as V1Import personal snapshots. Off unless asked for.
    bool RosterSnapshots = false,
    // V1 teams (teams2), stored as personal teams. Off unless asked for.
    bool Teams = false,
    // V1 raid settings (dailyRaidsPreferences), stored in the account settings. Off unless asked for.
    bool PlanningSettings = false
);

public sealed record ImportV1ProfileRequest(string? Username, string? Password, ImportV1Selection? Import);

public sealed record ImportPartResult(ImportPartStatus Status, string? Code, string? Message)
{
    public static ImportPartResult NotSelected() => new(ImportPartStatus.Skipped, "not_selected", null);
}

public sealed record ImportV1ProfileResponse(
    ImportPartResult TacticusUserId,
    ImportPartResult PersonalTacticusApiKey,
    ImportPartResult GuildApiToken,
    ImportPartResult OnslaughtProgress,
    ImportPartResult CampaignEventProgress,
    ImportPartResult Goals,
    // One outcome per source V1 goal (created/skipped/failed), one per linked unit when a pre-farm goal
    // fans out, plus one per automatically added
    // prerequisite — goals are created by this operation itself; nothing is returned for the caller to
    // submit elsewhere (rewrite-v1-goal-import).
    IReadOnlyList<V1GoalOutcome> Outcomes
)
{
    [JsonRequired]
    public ImportPartResult LegendaryEventPlans { get; init; } = ImportPartResult.NotSelected();

    /// <summary>One outcome per V1 event (ascending V1 id) when <c>legendaryEventPlans</c> was selected.</summary>
    [JsonRequired]
    public IReadOnlyList<V1LegendaryEventOutcome> LegendaryEventOutcomes { get; init; } = [];

    [JsonRequired]
    public ImportPartResult RosterSnapshots { get; init; } = ImportPartResult.NotSelected();

    /// <summary>One outcome per V1 roster snapshot, newest first, when <c>rosterSnapshots</c> was selected.</summary>
    [JsonRequired]
    public IReadOnlyList<V1RosterSnapshotOutcome> RosterSnapshotOutcomes { get; init; } = [];

    [JsonRequired]
    public ImportPartResult Teams { get; init; } = ImportPartResult.NotSelected();

    /// <summary>One outcome per processed V1 team, in V1 priority order, when <c>teams</c> was selected.</summary>
    [JsonRequired]
    public IReadOnlyList<V1TeamOutcome> TeamOutcomes { get; init; } = [];

    [JsonRequired]
    public ImportPartResult PlanningSettings { get; init; } = ImportPartResult.NotSelected();

    /// <summary>The project this run's imported goals went into; null when it created no goals.</summary>
    [JsonRequired]
    public Guid? ImportProjectId { get; init; }

    [JsonRequired]
    public Guid ProfileId { get; init; }
    [JsonRequired]
    public string? PlayerName { get; init; }
    [JsonRequired]
    public int PowerLevel { get; init; }
    [JsonRequired]
    public string? TacticusApiKeyMasked { get; init; }
    [JsonRequired]
    public string? TacticusUserIdMasked { get; init; }

    // Private prefill for the name step; see GetDisplayNameSuggestionAsync.
    [JsonRequired]
    public string? SuggestedDisplayName { get; init; }
}
