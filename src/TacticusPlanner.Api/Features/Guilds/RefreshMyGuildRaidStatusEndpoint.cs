using FastEndpoints;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

public sealed class RefreshMyGuildRaidStatusEndpoint : EndpointWithoutRequest<GuildRaidStatusResponse>
{
    public override void Configure()
    {
        Post("guild/raid-status/refresh");
        Summary(summary =>
        {
            summary.Summary = "Forces a Guild Raid status refresh for the caller's guild.";
            summary.Description = "Performs an upstream Guild Raid sync subject to a one-minute per-guild cooldown "
                + "measured from the last attempt, successful or failed; a request inside the cooldown returns the "
                + "current persisted result instead of calling upstream.";
            summary.Response<GuildRaidStatusResponse>(StatusCodes.Status200OK, "Current Guild Raid status after refresh.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "Guild access, synchronization, or token is not ready.");
            summary.Response(StatusCodes.Status422UnprocessableEntity, "Tacticus refused the stored Guild API key: it was revoked "
                + "or replaced, or lacks the Guild Raid scope (issueCode guildRaidTokenRejected).");
            summary.Response(StatusCodes.Status502BadGateway, "The credential's owner is no longer in a guild "
                + "(issueCode guildRaidKeyOwnerNotInGuild) or the upstream response was rejected.");
            summary.Response(StatusCodes.Status503ServiceUnavailable, "The upstream service is unavailable and no retained status exists, "
                + "or the last attempt (within the one-minute cooldown) produced no status yet.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        Guild guild;
        switch (await ReadyGuildResolver.ResolveAsync(db, profileId, ct))
        {
            case ReadyGuildResult.Ready ready:
                guild = ready.Guild;
                break;
            case ReadyGuildResult.NotReady notReady:
                AddError(notReady.Message, "guildRaidNotReady");
                await Send.ErrorsAsync(StatusCodes.Status409Conflict, ct);
                return;
            default:
                throw new InvalidOperationException("Unexpected guild readiness result.");
        }

        var result = await Resolve<GuildRaidStatusService>().RefreshAsync(guild, ct);
        switch (result)
        {
            case GuildRaidRefreshResult.Success success:
                await Send.OkAsync(success.Response, ct);
                break;
            case GuildRaidRefreshResult.Rejected rejected:
                AddError(rejected.Message, rejected.IssueCode);
                await Send.ErrorsAsync(
                    rejected.IssueCode == GuildRaidRefreshResult.TokenRejectedIssueCode
                        ? StatusCodes.Status422UnprocessableEntity
                        : StatusCodes.Status502BadGateway,
                    ct);
                break;
            case GuildRaidRefreshResult.Unavailable unavailable:
                AddError(unavailable.Message);
                await Send.ErrorsAsync(StatusCodes.Status503ServiceUnavailable, ct);
                break;
        }
    }
}
