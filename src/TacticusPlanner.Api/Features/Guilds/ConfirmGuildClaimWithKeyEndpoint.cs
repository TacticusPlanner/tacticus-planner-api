using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Lets a Leader or Co-Leader whose claim is pending confirm it with a working Guild API key of their registered guild,
/// even when the guild already has a confirmed leader (<c>guild-member-verification</c>). The key is only checked,
/// never stored: the guild keeps the key it has.
/// </summary>
public sealed class ConfirmGuildClaimWithKeyEndpoint : Endpoint<ConfirmGuildClaimWithKeyRequest, RegisteredGuildResponse>
{
    public override void Configure()
    {
        Post("guild/claim/confirm-with-key");
        Options(builder => builder.WithMetadata(UpstreamRateLimit.Slow));
        Summary(summary =>
        {
            summary.Summary = "Confirms the caller's own Leader or Co-Leader claim with a working Guild API key.";
            summary.Description = "Fetches the guild with the supplied key, which must answer for a registered guild "
                + "whose fresh roster shows the caller as Leader or Co-Leader. Saves that roster like a sync and "
                + "verifies the caller's pending claim. The guild's stored key and who configured it never change. "
                + "An already verified claim stays verified.";
            summary.Response<RegisteredGuildResponse>(StatusCodes.Status200OK, "The guild, with the caller's claim verified.");
            summary.Response(
                StatusCodes.Status400BadRequest,
                "Blank/invalid key, malformed upstream guild response, no Tacticus User ID configured, or the key's "
                    + "guild is not registered."
            );
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status429TooManyRequests, UpstreamRateLimit.ResponseDescription);
            summary.Response(
                StatusCodes.Status403Forbidden,
                "The caller is absent from the guild, below Co-Leader, or not linked to its roster; or "
                    + GuildSyncResult.ClaimRejected.IssueCode + ": a verified leader rejected the caller's claim."
            );
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "A database uniqueness or concurrency conflict.");
            summary.Response(TacticusApiKeyRejection.StatusCode, TacticusApiKeyRejection.ResponseDescription);
            summary.Response(StatusCodes.Status503ServiceUnavailable, "The Tacticus API is currently unavailable.");
        });
    }

    public override async Task HandleAsync(ConfirmGuildClaimWithKeyRequest req, CancellationToken ct)
    {
        var state = ProcessorState<CurrentUserState>();
        if (state.ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var token = req.GuildApiToken?.Trim() ?? string.Empty;
        if (token.Length == 0)
        {
            AddError(request => request.GuildApiToken, "A Guild API token is required.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        var profile = await db.Profiles
            .AsNoTracking()
            .Where(entity => entity.Id == profileId)
            .Select(entity => new { entity.TacticusUserId })
            .FirstOrDefaultAsync(ct);

        if (profile is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        if (profile.TacticusUserId is null)
        {
            AddError("A Tacticus User ID must be configured before confirming a guild claim.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var result = await Resolve<GuildSyncService>()
            .ConfirmWithKeyAsync(profileId, profile.TacticusUserId.Value, token, ct);

        if (result is GuildSyncResult.Success success)
        {
            var assignedNames = await GuildProjection.LoadAssignedNamesAsync(db, success.Guild.Id, ct);
            await Send.OkAsync(GuildProjection.Build(success.Guild, success.CallerMember, assignedNames), ct);
            return;
        }

        AddError(GuildSyncResultMapper.GetMessage(result), GuildSyncResultMapper.GetIssueCode(result));
        await Send.ErrorsAsync(GuildSyncResultMapper.GetStatusCode(result), ct);
    }
}

/// <summary>A Guild API key of the caller's guild; checked, never stored.</summary>
public sealed record ConfirmGuildClaimWithKeyRequest(string GuildApiToken);
