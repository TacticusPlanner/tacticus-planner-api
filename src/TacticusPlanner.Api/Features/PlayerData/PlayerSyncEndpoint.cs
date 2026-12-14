using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.PlayerData;

/// <summary>
/// Syncs the authenticated profile's player data from the Tacticus API: fetches the player endpoint,
/// transforms and normalizes the response (never storing it raw — ADR 0007), and persists it as a
/// player-data snapshot via <see cref="PlayerDataSyncService"/> (also used by
/// <c>ImportV1ProfileEndpoint</c>, so a V1 import that selects goals does not depend on this endpoint
/// having run first). Every successful response is transformed and canonically hashed; only chunks
/// whose transformed content changed are replaced. A successful unchanged sync still advances the
/// snapshot's sync timestamp.
/// </summary>
public sealed class PlayerSyncEndpoint : EndpointWithoutRequest<PlayerDataManifest>
{
    public override void Configure()
    {
        Post("player-data/sync");
        Options(builder => builder.WithMetadata(UpstreamRateLimit.PlayerSync));
        Summary(summary =>
        {
            summary.Summary = "Syncs the authenticated user's player data from the Tacticus API.";
            summary.Description = "Fetches the current player from the Tacticus API, transforms it into "
                + "normalized chunks, and persists chunks whose canonical content hash changed. The game "
                + "configuration hash is retained as metadata and does not suppress player-content updates.";
            summary.Response<PlayerDataManifest>(StatusCodes.Status200OK, "The current player-data manifest.");
            summary.Response(StatusCodes.Status400BadRequest, "No Tacticus API key is configured, or the Tacticus API could not fetch the player for it.");
            summary.Response(TacticusApiKeyRejection.StatusCode, TacticusApiKeyRejection.ResponseDescription);
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status429TooManyRequests, UpstreamRateLimit.ResponseDescription);
            summary.Response(StatusCodes.Status503ServiceUnavailable, "The Tacticus API failed or timed out (upstreamUnavailable).");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated user has not signed up yet.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var state = ProcessorState<CurrentUserState>();
        if (state.ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();

        // TacticusIntegration is keyed 1:1 by the same ProfileId, so this is a direct primary-key lookup —
        // no profile join, and the (potentially large) PlayerDataSnapshot row isn't touched yet.
        var apiKey = await db.TacticusIntegrations
            .Where(entity => entity.Id == profileId)
            .Select(entity => entity.TacticusApiKey)
            .FirstOrDefaultAsync(ct);
        if (apiKey is null)
        {
            AddError("No Tacticus API key is configured for this profile.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var result = await Resolve<PlayerDataSyncService>().SyncAsync(profileId, apiKey, ct);
        if (PlayerDataSyncEvents.For(result, ConnectionSource.Sync) is { } syncEvent)
            Resolve<ProductEventReporter>().Report(profileId, syncEvent);

        if (result is PlayerDataSyncResult.UpstreamUnavailable)
        {
            await this.SendProblemAsync(
                StatusCodes.Status503ServiceUnavailable, ct, "The Tacticus API is currently unavailable. Try again shortly.");
            return;
        }

        if (result is PlayerDataSyncResult.UpstreamRejected { KeyForbidden: true })
        {
            await this.SendProblemAsync(
                TacticusApiKeyRejection.StatusCode, ct, PlayerDataSyncProblems.KeyForbiddenDetail, TacticusApiKeyRejection.IssueCode);
            return;
        }

        if (result is not PlayerDataSyncResult.Success success)
        {
            AddError("The Tacticus API could not fetch player data for the configured key.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        await Send.OkAsync(PlayerDataManifestBuilder.Build(success.Snapshot), ct);
    }
}

/// <summary>Problem texts shared by the endpoints that sync player data from the Tacticus API.</summary>
public static class PlayerDataSyncProblems
{
    public const string KeyForbiddenDetail =
        "Tacticus didn't accept your API key. It was revoked or replaced in the game, or it lacks the Player scope. "
        + "Create a new key in the game and save it in your account settings.";
}

/// <summary>The <see cref="PlayerDataSynced"/> event a sync result reports: the account's first success, or any
/// failure. A repeat success reports nothing (syncs run on every visit, so reporting them would cost most of the
/// event budget for no answer).</summary>
public static class PlayerDataSyncEvents
{
    public static PlayerDataSynced? For(PlayerDataSyncResult result, ConnectionSource source) => result switch
    {
        PlayerDataSyncResult.Success { IsFirst: true } => new PlayerDataSynced(source, SyncOutcome.Ok, IsFirst: true),
        PlayerDataSyncResult.Success => null,
        PlayerDataSyncResult.UpstreamRejected { KeyForbidden: true } =>
            new PlayerDataSynced(source, SyncOutcome.KeyRefused, IsFirst: false),
        PlayerDataSyncResult.UpstreamRejected => new PlayerDataSynced(source, SyncOutcome.UpstreamRejected, IsFirst: false),
        PlayerDataSyncResult.UpstreamUnavailable => new PlayerDataSynced(source, SyncOutcome.UpstreamUnavailable, IsFirst: false),
        _ => null,
    };
}
