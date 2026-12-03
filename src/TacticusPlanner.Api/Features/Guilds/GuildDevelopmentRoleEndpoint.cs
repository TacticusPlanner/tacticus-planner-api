using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <param name="Role">The role to see the guild as, or null for the caller's game role.</param>
public sealed record SetGuildDevelopmentRoleRequest(GuildRole? Role);

public sealed class SetGuildDevelopmentRoleEndpoint : Endpoint<SetGuildDevelopmentRoleRequest, RegisteredGuildResponse>
{
    public override void Configure()
    {
        Put("guild/development/role");
        Summary(summary =>
        {
            summary.Summary = "Testing only: stores the role the caller sees their guild as.";
            summary.Description = "Answers 404 in Production, and unless Guilds:Development:RoleSwitch is on. The pick is "
                + "kept in memory across roster saves until the caller picks their game role (null) or the API restarts. "
                + "Claims are re-evaluated, so the key holder picking Leader is confirmed by the key. A pick calls nothing "
                + "upstream; a reset the API no longer remembers the game role for (after a restart) syncs the roster "
                + "with the stored Guild API key instead.";
            summary.Response<RegisteredGuildResponse>(StatusCodes.Status200OK, "The guild as the caller now sees it.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status404NotFound,
                "The role switch is off, or the authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked, or concurrency.");
            summary.Response(StatusCodes.Status400BadRequest, "A reset's roster sync was refused upstream.");
            summary.Response(StatusCodes.Status503ServiceUnavailable, "A reset's roster sync could not reach the Tacticus API.");
        });
    }

    public override async Task HandleAsync(SetGuildDevelopmentRoleRequest req, CancellationToken ct)
    {
        // Off in Production whatever the configuration says (GuildDevelopmentSwitches): nothing changes.
        if (!Resolve<GuildDevelopmentSwitches>().RoleSwitch)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId
            || !await db.Profiles.AnyAsync(profile => profile.Id == profileId, ct))
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var guild = await db.Guilds.Include(entity => entity.Members)
            .SingleOrDefaultAsync(entity => entity.Members.Any(member => member.ProfileId == profileId), ct);
        if (guild is null)
        {
            await this.SendProblemAsync(
                StatusCodes.Status409Conflict, ct, "No registered guild is linked to this profile.",
                GuildManagerAccess.NotLinkedIssueCode);
            return;
        }

        var caller = guild.Members.First(member => member.ProfileId == profileId);
        var roles = Resolve<GuildDevelopmentRoles>();
        if (req.Role is { } role)
        {
            roles.Pick(profileId, role, caller.Role);
            caller.Role = role;
        }
        else if (roles.GameRoleOf(profileId) is { } gameRole)
        {
            caller.Role = gameRole;
        }
        else
        {
            // Nothing remembered (the API restarted since the pick): the roster sync stores the game role again.
            db.ChangeTracker.Clear();
            if (await Resolve<GuildSyncService>().RefreshRosterAsync(guild.Id, ct) is { } failure)
            {
                AddError(GuildSyncResultMapper.GetMessage(failure), GuildSyncResultMapper.GetIssueCode(failure));
                await Send.ErrorsAsync(GuildSyncResultMapper.GetStatusCode(failure), ct);
                return;
            }

            guild = await db.Guilds.AsNoTracking().Include(entity => entity.Members).SingleAsync(entity => entity.Id == guild.Id, ct);
            caller = guild.Members.First(member => member.ProfileId == profileId);
            await Send.OkAsync(
                GuildProjection.Build(guild, caller, await GuildProjection.LoadAssignedNamesAsync(db, guild.Id, ct)), ct);
            return;
        }

        await Resolve<GuildClaimEvaluator>().ApplyAsync(guild, ct);
        if (await GuildManagerAccess.TrySaveAsync(this, db, ct))
        {
            // Forget the pick only once the game role is stored, so a failed reset can be retried.
            if (req.Role is null)
            {
                roles.Clear(profileId);
            }

            await Send.OkAsync(
                GuildProjection.Build(guild, caller, await GuildProjection.LoadAssignedNamesAsync(db, guild.Id, ct)), ct);
        }
    }
}
