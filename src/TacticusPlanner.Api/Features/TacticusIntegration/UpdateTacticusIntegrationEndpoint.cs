using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.CurrentUser;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;
using TacticusPlanner.Persistence.Encryption;
using TacticusIntegrationEntity = TacticusPlanner.Domain.Profiles.TacticusIntegration;

namespace TacticusPlanner.Api.Features.TacticusIntegration;

public sealed class UpdateTacticusIntegrationEndpoint
    : Endpoint<UpdateTacticusIntegrationRequest, UpdateTacticusIntegrationResponse>
{
    public override void Configure()
    {
        Put("account/tacticus-integration");
        Options(builder => builder.WithMetadata(UpstreamRateLimit.Fast));
        Summary(summary =>
        {
            summary.Summary = "Updates the authenticated user's Tacticus integration settings.";
            summary.Description = "The Tacticus API key is only revalidated and updated when a new value is "
                + "supplied; omit it to change only the Tacticus user id. The user id can be updated or removed "
                + "independently — set clearTacticusUserId to remove it without touching the stored API key.";
            summary.Response<UpdateTacticusIntegrationResponse>(
                StatusCodes.Status200OK,
                "The saved Tacticus integration summary."
            );
            summary.Response(
                StatusCodes.Status400BadRequest,
                "The Tacticus API key is missing or invalid, or the Tacticus user id is not a GUID."
            );
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status429TooManyRequests, UpstreamRateLimit.ResponseDescription);
            summary.Response(StatusCodes.Status403Forbidden, "The authenticated user cannot access the API.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated user has not signed up yet.");
            summary.Response(
                StatusCodes.Status409Conflict,
                $"{TacticusUserIdAssignment.ConflictIssueCode}: the Tacticus user id is already linked to another profile."
            );
        });
    }

    public override async Task HandleAsync(UpdateTacticusIntegrationRequest req, CancellationToken ct)
    {
        var state = ProcessorState<CurrentUserState>();
        if (state.ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        var profile = await db.Profiles
            .Include(entity => entity.TacticusIntegration)
            .FirstOrDefaultAsync(entity => entity.Id == profileId, ct);

        if (profile is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        string? newTacticusUserId = null;
        if (!req.ClearTacticusUserId && Normalize(req.TacticusUserId) is { } suppliedUserId)
        {
            newTacticusUserId = TacticusUserIdAssignment.Normalize(suppliedUserId);
            if (newTacticusUserId is null)
            {
                AddError(request => request.TacticusUserId!, "The Tacticus user id must be a GUID.");
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }
        }

        var integration = profile.TacticusIntegration;
        var newApiKey = Normalize(req.TacticusApiKey);
        var hadKey = integration?.TacticusApiKey is not null;

        string? playerName = null;
        int? powerLevel = null;

        if (newApiKey is not null)
        {
            var validation = await Resolve<TacticusApiKeyValidator>().ValidateAsync(newApiKey, ct);
            if (validation.Player is not { } player)
            {
                ReportRejectedKey(profileId, !hadKey, validation.RejectionReason);
                if (validation.UpstreamFailure is { } upstreamFailure)
                    throw upstreamFailure;
                AddError(request => request.TacticusApiKey, "The Tacticus API key could not be validated.");
                await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
                return;
            }

            playerName = player.Name;
            powerLevel = player.PowerLevel;

            if (integration is null)
            {
                integration = new TacticusIntegrationEntity { Id = profile.Id };
                db.TacticusIntegrations.Add(integration);
            }

            var now = Resolve<TimeProvider>().GetUtcNow();
            integration.TacticusApiKey = newApiKey;
            integration.TacticusSyncLastAttemptedAt = now;
            integration.TacticusSyncLastSucceededAt = now;
        }
        else if (integration?.TacticusApiKey is null)
        {
            AddError(request => request.TacticusApiKey, "The Tacticus API key is required.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (req.ClearTacticusUserId || newTacticusUserId is not null)
        {
            await TacticusUserIdAssignment.AssignAsync(db, Resolve<IColumnHashService>(), profile, newTacticusUserId, ct);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (TacticusUserIdAssignment.IsConflict(exception))
        {
            // The conflict discards a key submitted in the same request too.
            if (newApiKey is not null)
                ReportRejectedKey(profileId, !hadKey, KeyRejectionReason.InUse);
            await this.SendProblemAsync(
                StatusCodes.Status409Conflict,
                ct,
                "This Tacticus user id is already linked to another profile.",
                TacticusUserIdAssignment.ConflictIssueCode
            );
            return;
        }

        if (newApiKey is not null)
        {
            var events = new List<ProductEvent>
            {
                new TacticusAccountConnected(ConnectionSource.Settings, ConnectionOutcome.Ok, !hadKey),
            };
            // Setup is finished once the account has both a key and a chosen name.
            if (!hadKey && profile.DisplayName != GetCurrentUserEndpoint.NoDisplayName)
                events.Add(new AccountSetupCompleted(SetupStep.TacticusKey));
            Resolve<ProductEventReporter>().Report(profileId, events);
        }

        await Send.OkAsync(new UpdateTacticusIntegrationResponse(
            profile.Id.Value,
            profile.TacticusUserId is not null,
            integration?.TacticusApiKey is not null,
            playerName,
            powerLevel,
            SecretMasker.Mask(integration?.TacticusApiKey),
            SecretMasker.Mask(profile.TacticusUserId?.Value),
            profile.TacticusUserId?.Value
        ), ct);
    }

    private void ReportRejectedKey(ProfileId profileId, bool isFirst, KeyRejectionReason reason) =>
        Resolve<ProductEventReporter>().Report(
            profileId,
            new TacticusAccountConnected(ConnectionSource.Settings, ConnectionOutcome.Rejected, isFirst, reason));

    private static string? Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

public sealed record UpdateTacticusIntegrationRequest(
    string? TacticusApiKey,
    string? TacticusUserId,
    bool ClearTacticusUserId = false
);

public sealed record UpdateTacticusIntegrationResponse(
    Guid ProfileId,
    bool TacticusUserIdConfigured,
    bool TacticusApiKeyConfigured,
    string? PlayerName,
    int? PowerLevel,
    string? TacticusApiKeyMasked,
    string? TacticusUserIdMasked,
    // The owner's own in-game id in full; see CurrentUserResponse.TacticusUserId.
    string? TacticusUserId
);
