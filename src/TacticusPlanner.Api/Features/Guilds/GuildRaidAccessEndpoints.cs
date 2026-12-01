using FastEndpoints;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.FeatureFlags;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The guild's stored raid access levels; Leaders and Co-Leaders always read the whole guild.</summary>
public sealed record GuildRaidAccessSettings(GuildRaidAccessLevel Officer, GuildRaidAccessLevel Member)
{
    public static GuildRaidAccessSettings Of(Guild guild) => new(guild.RaidAccessOfficer, guild.RaidAccessMember);
}

/// <param name="Officer">What Officers may read; required.</param>
/// <param name="Member">What Members may read; required.</param>
public sealed record SetGuildRaidAccessRequest(GuildRaidAccessLevel? Officer, GuildRaidAccessLevel? Member);

public sealed record GuildRaidAccessResponse(GuildRaidAccessSettings RaidAccess, GuildRaidAccess CallerRaidAccess);

public sealed class SetGuildRaidAccessEndpoint : Endpoint<SetGuildRaidAccessRequest, GuildRaidAccessResponse>
{
    public override void Configure()
    {
        Put("guild/raid-access");
        this.RequireFeature(FeatureFlags.FeatureFlags.GuildRaidPerformance);
        Summary(summary =>
        {
            summary.Summary = "Sets how much of the guild's raid hits Officers and Members may read.";
            summary.Description = "For a confirmed Leader or Co-Leader. Leaders and Co-Leaders always read the whole "
                + "guild. Applies to the next read and never calls the Tacticus API.";
            summary.Response<GuildRaidAccessResponse>(StatusCodes.Status200OK, "The stored levels and the caller's access.");
            summary.Response(StatusCodes.Status400BadRequest, "A level is missing or not one of the four values.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden,
                "guildVerificationRequired: the caller is not a confirmed Leader or Co-Leader.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked, or concurrency.");
        });
    }

    public override async Task HandleAsync(SetGuildRaidAccessRequest req, CancellationToken ct)
    {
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
        guild.RaidAccessOfficer = req.Officer!.Value;
        guild.RaidAccessMember = req.Member!.Value;
        if (await GuildManagerAccess.TrySaveAsync(this, db, ct))
        {
            await Send.OkAsync(
                new GuildRaidAccessResponse(GuildRaidAccessSettings.Of(guild), GuildRaidAccessPolicy.Effective(caller, guild)), ct);
        }
    }
}
