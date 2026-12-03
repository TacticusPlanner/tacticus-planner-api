using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Leaves the caller's guild in Planner: unlinks the caller from the roster row they are linked to, the same way a
/// fresh roster of another guild severs a stale link (<see cref="GuildClaimEvaluator.Unlink"/>). Open to every
/// linked member with no role check and no upstream call, because it removes nothing but the caller's own access:
/// a player who left the guild in Tacticus, and whose guild can no longer sync, is otherwise stuck with it. The
/// guild, its roster row and its raid history stay; the guild's next successful sync drops the row, or links the
/// caller again while they are still in the guild.
/// </summary>
public sealed class LeaveGuildEndpoint : EndpointWithoutRequest
{
    public override void Configure()
    {
        Delete("guild/membership");
        Summary(summary =>
        {
            summary.Summary = "Unlinks the caller from their guild in Planner.";
            summary.Description = "Any linked member may call it: it makes no Tacticus call and checks no role, as it "
                + "only removes the caller's own link. The guild, its roster and its raid history are kept. "
                + "Afterwards GET guild answers unregistered, so the caller can register or join another guild. "
                + "The guild's next successful sync links the caller again if they are still in it in Tacticus. "
                + "Answers 204 as well when the caller is linked to no guild.";
            summary.Response(StatusCodes.Status204NoContent, "The caller is linked to no guild.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(
                StatusCodes.Status404NotFound,
                "The authenticated account/profile has not been provisioned."
            );
            summary.Response(
                StatusCodes.Status409Conflict,
                GuildManagerAccess.ConcurrencyIssueCode + ": the guild changed while leaving it. Retry."
            );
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

        // Unique on profile_id: a profile is on at most one guild's roster.
        var membership = await db.GuildMembers.SingleOrDefaultAsync(member => member.ProfileId == profileId, ct);
        if (membership is not null)
        {
            GuildClaimEvaluator.Unlink(membership);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                await this.SendProblemAsync(
                    StatusCodes.Status409Conflict,
                    ct,
                    "The guild changed while you were leaving it. Please retry.",
                    GuildManagerAccess.ConcurrencyIssueCode);
                return;
            }
        }

        await Send.NoContentAsync(ct);
    }
}
