using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Registers a Tacticus guild for the authenticated Leader or Co-Leader (Guild Phase 1). Validates the
/// token against the Tacticus API, requires the caller to appear as Leader/Co-Leader in the fresh response,
/// then runs the shared <see cref="GuildSyncService"/> and persists the encrypted token.
/// </summary>
public sealed class RegisterGuildEndpoint : Endpoint<RegisterGuildRequest, RegisteredGuildResponse>
{
    public override void Configure()
    {
        Post("guild/register");
        Options(builder => builder.WithMetadata(UpstreamRateLimit.Slow));
        Summary(summary =>
        {
            summary.Summary = "Registers a Tacticus guild using an API token with the Guild and Guild Raid scopes.";
            summary.Description = "Requires the caller to have a configured Tacticus User ID and to appear "
                + "as the guild's Leader or Co-Leader in the upstream response. Performs a complete "
                + "synchronization and persists the encrypted token. Re-registering an already-registered "
                + "guild updates it rather than duplicating it.";
            summary.Response<RegisteredGuildResponse>(StatusCodes.Status200OK, "The newly registered guild.");
            summary.Response(
                StatusCodes.Status400BadRequest,
                "Blank/invalid token, a token without Guild Raid access, malformed upstream guild response, or no Tacticus User ID configured."
            );
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status429TooManyRequests, UpstreamRateLimit.ResponseDescription);
            summary.Response(
                StatusCodes.Status403Forbidden,
                "The caller is absent from the guild or below Co-Leader; or guildVerificationRequired: the guild has a "
                    + "confirmed leader and the caller is not confirmed, so the stored key was kept."
            );
            summary.Response(
                StatusCodes.Status404NotFound,
                "The authenticated account/profile has not been provisioned."
            );
            summary.Response(
                StatusCodes.Status409Conflict,
                "A database uniqueness conflict with an existing guild or membership."
            );
            summary.Response(TacticusApiKeyRejection.StatusCode, TacticusApiKeyRejection.ResponseDescription);
            summary.Response(StatusCodes.Status503ServiceUnavailable, "The Tacticus API is currently unavailable.");
        });
    }

    public override async Task HandleAsync(RegisterGuildRequest req, CancellationToken ct)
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
            AddError("A Tacticus User ID must be configured before registering a guild.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var result = await Resolve<GuildSyncService>()
            .SynchronizeAsync(profileId, profile.TacticusUserId.Value, token, persistToken: true, ct: ct);

        if (result is GuildSyncResult.Success success)
        {
            if (success.WasCreated)
            {
                ProductAnalyticsReporter.TryReport(
                    Resolve<ILogger<RegisterGuildEndpoint>>(),
                    "guild_registered",
                    () =>
                    {
                        var analyticsId = Resolve<AnalyticsIdentityDeriver>()
                            .Derive(profileId, AnalyticsIdentityDeriver.PostHogDestination);
                        Resolve<IProductAnalytics>().GuildRegistered(analyticsId);
                    }
                );
            }

            var assignedNames = await GuildProjection.LoadAssignedNamesAsync(Resolve<PlannerDbContext>(), success.Guild.Id, ct);
            await Send.OkAsync(GuildProjection.Build(success.Guild, success.CallerMember, assignedNames), ct);
            return;
        }

        AddError(GuildSyncResultMapper.GetMessage(result), GuildSyncResultMapper.GetIssueCode(result));
        await Send.ErrorsAsync(GuildSyncResultMapper.GetStatusCode(result), ct);
    }
}

public sealed record RegisterGuildRequest(string GuildApiToken);
