using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The checks shared by the hits and summary reads (spec: guild-raid-performance): a linked caller, their
/// effective raid access, and a season the guild stored. Authorized from the persisted role (guild-authority).</summary>
internal static class GuildRaidReadAccess
{
    public const string AccessDeniedIssueCode = "guildRaidAccessDenied";
    public const string SeasonNotFoundIssueCode = "guildRaidSeasonNotFound";

    public sealed record Context(Guild Guild, GuildMember Caller, GuildRaidAccess Access, GuildRaidSeason Season);

    /// <summary>Answers the request and returns <see langword="null"/> when the caller may not read
    /// <paramref name="seasonNumber"/>; <paramref name="allowed"/> decides which levels may.</summary>
    public static async Task<Context?> ResolveAsync(
        IEndpoint endpoint, PlannerDbContext db, ProfileId? profileId, int seasonNumber,
        Func<GuildRaidAccess, bool> allowed, CancellationToken ct)
    {
        if (profileId is not { } callerId || !await db.Profiles.AnyAsync(profile => profile.Id == callerId, ct))
        {
            await endpoint.SendNotFoundProblemAsync(ct);
            return null;
        }

        var guildId = await db.GuildMembers.AsNoTracking()
            .Where(member => member.ProfileId == callerId)
            .Select(member => (GuildId?)member.GuildId)
            .SingleOrDefaultAsync(ct);
        if (guildId is null)
        {
            await endpoint.SendProblemAsync(
                StatusCodes.Status409Conflict, ct, "No registered guild is linked to this profile.",
                GuildManagerAccess.NotLinkedIssueCode);
            return null;
        }

        var guild = await db.Guilds.AsNoTracking().Include(entity => entity.Members)
            .SingleAsync(entity => entity.Id == guildId, ct);
        var caller = guild.Members.First(member => member.ProfileId == callerId);
        var access = GuildRaidAccessPolicy.Effective(caller, guild);
        if (!allowed(access))
        {
            await endpoint.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's raid access level does not allow this read.",
                AccessDeniedIssueCode);
            return null;
        }

        var season = await db.GuildRaidSeasons.AsNoTracking()
            .SingleOrDefaultAsync(entity => entity.GuildId == guild.Id && entity.SeasonNumber == seasonNumber, ct);
        if (season is null)
        {
            await endpoint.SendProblemAsync(
                StatusCodes.Status404NotFound, ct, "The guild has no stored hits for this season.", SeasonNotFoundIssueCode);
            return null;
        }

        return new Context(guild, caller, access, season);
    }

    /// <summary>The guild's players for <paramref name="hashes"/>, recording any a hit names that is missing so every
    /// hit has a player id.</summary>
    public static async Task<IReadOnlyDictionary<string, GuildRaidPlayerRef>> PlayersAsync(
        PlannerDbContext db, GuildPlayerRegistry registry, Context context,
        IReadOnlyCollection<(TacticusUserIdHash Hash, string? Suffix)> hashes, CancellationToken ct)
    {
        var players = await db.GuildPlayers.AsNoTracking().Where(player => player.GuildId == context.Guild.Id).ToListAsync(ct);
        var known = players.Select(player => GuildClaimEvaluator.Key(player.TacticusUserIdHash)).ToHashSet(StringComparer.Ordinal);
        var missing = hashes.Where(entry => !known.Contains(GuildClaimEvaluator.Key(entry.Hash))).ToList();
        if (missing.Count > 0)
        {
            await registry.AddAsync(context.Guild.Id, missing, ct);
            players = await db.GuildPlayers.AsNoTracking().Where(player => player.GuildId == context.Guild.Id).ToListAsync(ct);
        }

        return GuildRaidPlayers.Resolve(players, context.Guild.Members, context.Caller.TacticusUserIdHash);
    }
}

public sealed record GuildRaidHitUnit(string UnitId, GuildRaidAttackUnitKind Kind, int Position, int Power);

public sealed record GuildRaidHit(
    GuildRaidPlayerRef Player,
    int Tier,
    int Set,
    int EncounterIndex,
    GuildRaidEncounterType EncounterType,
    string UnitSetId,
    int? ProgressionIndex,
    GuildRaidDifficulty Difficulty,
    int DamageDealt,
    GuildRaidDamageType DamageType,
    int RemainingHp,
    int MaximumHp,
    DateTimeOffset? StartedAt,
    DateTimeOffset CompletedAt,
    IReadOnlyList<GuildRaidHitUnit> Units);

public sealed record GuildRaidHitsResponse(int Season, IReadOnlyList<GuildRaidHit> Hits);

public sealed class GetGuildRaidHitsEndpoint : EndpointWithoutRequest<GuildRaidHitsResponse>
{
    public override void Configure()
    {
        Get("guild/raid/seasons/{season}/hits");
        Summary(summary =>
        {
            summary.Summary = "Lists a stored raid season's hits, as far as the caller's raid access allows.";
            summary.Description = "WholeGuild: every hit. Own and OwnAndAggregates: the caller's own. Completion order. "
                + "Never calls the Tacticus API and returns no hash, full Tacticus user id or profile id.";
            summary.Response<GuildRaidHitsResponse>(StatusCodes.Status200OK, "The season's hits.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden, "guildRaidAccessDenied: GuildAggregates or None.");
            summary.Response(StatusCodes.Status404NotFound,
                "The profile is not provisioned, or guildRaidSeasonNotFound: the guild stored no such season.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveAsync(
                this, db, ProcessorState<CurrentUserState>().ProfileId, Route<int>("season"),
                GuildRaidAccessPolicy.ReadsOwn, ct) is not { } context)
        {
            return;
        }

        var query = db.GuildRaidAttacks.AsNoTracking().Where(attack => attack.GuildRaidSeasonId == context.Season.Id);
        var attacks = new List<GuildRaidAttack>();
        if (context.Access == GuildRaidAccess.WholeGuild)
        {
            attacks = await query.OrderBy(attack => attack.CompletedAt).ToListAsync(ct);
        }
        else if (context.Caller.TacticusUserIdHash is { } callerHash)
        {
            attacks = await query.Where(attack => attack.TacticusUserIdHash == callerHash)
                .OrderBy(attack => attack.CompletedAt).ToListAsync(ct);
        }

        var players = await GuildRaidReadAccess.PlayersAsync(
            db, Resolve<GuildPlayerRegistry>(), context,
            [.. attacks.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)).Distinct()], ct);
        var hits = attacks.Select(attack => new GuildRaidHit(
                players[GuildClaimEvaluator.Key(attack.TacticusUserIdHash)],
                attack.Tier,
                attack.Set,
                attack.EncounterIndex,
                attack.EncounterType,
                attack.UnitSetId,
                attack.ProgressionIndex,
                attack.Difficulty,
                attack.DamageDealt,
                attack.DamageType,
                attack.RemainingHp,
                attack.MaximumHp,
                attack.StartedAt,
                attack.CompletedAt,
                [.. attack.Units.OrderBy(unit => unit.Kind).ThenBy(unit => unit.Position)
                    .Select(unit => new GuildRaidHitUnit(unit.UnitId, unit.Kind, unit.Position, unit.Power))]))
            .ToList();

        await Send.OkAsync(new GuildRaidHitsResponse(context.Season.SeasonNumber, hits), ct);
    }
}
