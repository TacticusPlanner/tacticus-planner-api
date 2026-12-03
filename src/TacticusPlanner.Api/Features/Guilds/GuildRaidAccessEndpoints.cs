using FastEndpoints;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The guild's stored raid access levels; Leaders and Co-Leaders always read the whole guild.</summary>
public sealed record GuildRaidAccessSettings(GuildRaidAccessLevel Officer, GuildRaidAccessLevel Member)
{
    public static GuildRaidAccessSettings Of(GuildRaidSettings settings) =>
        new(settings.AccessOf(GuildRole.Officer), settings.AccessOf(GuildRole.Member));
}

/// <param name="Revision">The Guild Raid settings revision the caller read (<c>GET guild/raid/settings</c>); required.
/// The levels are part of the settings, so a save of either moves it.</param>
/// <param name="Officer">What Officers may read; required.</param>
/// <param name="Member">What Members may read; required.</param>
public sealed record SetGuildRaidAccessRequest(long? Revision, GuildRaidAccessLevel? Officer, GuildRaidAccessLevel? Member);

/// <param name="Revision">The Guild Raid settings revision after the save.</param>
public sealed record GuildRaidAccessResponse(GuildRaidAccessSettings RaidAccess, GuildRaidAccess CallerRaidAccess, long Revision);

public sealed class SetGuildRaidAccessEndpoint : Endpoint<SetGuildRaidAccessRequest, GuildRaidAccessResponse>
{
    public override void Configure()
    {
        Put("guild/raid-access");
        Summary(summary =>
        {
            summary.Summary = "Sets how much of the guild's raid hits Officers and Members may read.";
            summary.Description = "For a confirmed Leader or Co-Leader. Leaders and Co-Leaders always read the whole "
                + "guild. The levels are part of the Guild Raid settings: send the settings revision you read; another "
                + "change since answers 409 concurrency. Applies to the next read and never calls the Tacticus API.";
            summary.Response<GuildRaidAccessResponse>(StatusCodes.Status200OK, "The stored levels and the caller's access.");
            summary.Response(StatusCodes.Status400BadRequest,
                "The revision is missing, or a level is missing or not one of the four values.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden,
                "guildVerificationRequired: the caller is not a confirmed Leader or Co-Leader.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked, or concurrency.");
        });
    }

    public override async Task HandleAsync(SetGuildRaidAccessRequest req, CancellationToken ct)
    {
        if (req.Revision is not >= 0)
        {
            AddError(request => request.Revision!, "Revision is required.");
        }

        if (req.Officer is null)
        {
            AddError(request => request.Officer!, "Officer is required.");
        }

        if (req.Member is null)
        {
            AddError(request => request.Member!, "Member is required.");
        }

        if (ValidationFailed)
        {
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        if (await GuildManagerAccess.ResolveAsync(this, db, ProcessorState<CurrentUserState>().ProfileId, ct) is not { } access)
        {
            return;
        }

        var (guild, caller) = access;
        var savedBy = await GuildRaidSettingsView.SavedByAsync(db, guild.Id, caller, ct);
        var now = Resolve<TimeProvider>().GetUtcNow();
        var saved = await GuildRaidSettingsStore.UpdateAsync(db, guild.Id, current => current.Revision != req.Revision
            ? null
            : current with
            {
                Revision = current.Revision + 1,
                UpdatedAt = now,
                UpdatedByPlayerId = savedBy?.Id.Value,
                Access = new Dictionary<GuildRole, GuildRaidAccessLevel>
                {
                    [GuildRole.Officer] = req.Officer!.Value,
                    [GuildRole.Member] = req.Member!.Value,
                },
            }, ct);
        if (saved is null)
        {
            await this.SendProblemAsync(
                StatusCodes.Status409Conflict, ct, "The Guild Raid settings changed since they were read. Reload and retry.",
                GuildManagerAccess.ConcurrencyIssueCode);
            return;
        }

        await Send.OkAsync(
            new GuildRaidAccessResponse(
                GuildRaidAccessSettings.Of(saved), GuildRaidAccessPolicy.Effective(caller, saved), saved.Revision),
            ct);
    }
}
