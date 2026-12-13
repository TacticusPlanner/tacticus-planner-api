using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The checks shared by the hits and summary reads (spec: guild-raid-performance): a linked caller, their
/// effective raid access, and a season the guild stored. Authorized from the persisted role (guild-authority).</summary>
internal static class GuildRaidReadAccess
{
    public const string AccessDeniedIssueCode = "guildRaidAccessDenied";
    public const string SeasonNotFoundIssueCode = "guildRaidSeasonNotFound";
    public const string SeasonSummarizedIssueCode = "guildRaidSeasonSummarized";

    public sealed record Context(Guild Guild, GuildMember Caller, GuildRaidAccess Access, GuildRaidSeason Season);

    /// <summary>Answers the request and returns <see langword="null"/> when the caller may not read
    /// <paramref name="seasonNumber"/> (null: <c>latest</c>, the newest season with a hit, else the newest stored
    /// season, so a season that has only just started does not open empty); <paramref name="allowed"/> decides which
    /// levels may.</summary>
    public static async Task<Context?> ResolveAsync(
        IEndpoint endpoint, PlannerDbContext db, ProfileId? profileId, int? seasonNumber,
        Func<GuildRaidAccess, bool> allowed, CancellationToken ct)
    {
        if (await ResolveCallerAsync(endpoint, db, profileId, ct) is not { } linked)
        {
            return null;
        }

        var (guild, caller) = linked;

        var access = GuildRaidAccessPolicy.Effective(caller, guild);
        if (!allowed(access))
        {
            await endpoint.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's raid access level does not allow this read.",
                AccessDeniedIssueCode);
            return null;
        }

        var seasons = db.GuildRaidSeasons.AsNoTracking().Where(entity => entity.GuildId == guild.Id);
        var season = seasonNumber is { } number
            ? await seasons.SingleOrDefaultAsync(entity => entity.SeasonNumber == number, ct)
            : await seasons
                .OrderByDescending(entity => entity.Attacks.Any() || entity.SummaryRows.Any())
                .ThenByDescending(entity => entity.SeasonNumber)
                .FirstOrDefaultAsync(ct);
        if (season is null)
        {
            await endpoint.SendProblemAsync(
                StatusCodes.Status404NotFound, ct, "The guild has no stored hits for this season.", SeasonNotFoundIssueCode);
            return null;
        }

        return new Context(guild, caller, access, season);
    }

    /// <summary>The caller's guild, untracked with its members, whatever their role, claim or access; answers the
    /// request and returns <see langword="null"/> when the profile is not provisioned or no guild is linked.</summary>
    public static async Task<(Guild Guild, GuildMember Caller)?> ResolveCallerAsync(
        IEndpoint endpoint, PlannerDbContext db, ProfileId? profileId, CancellationToken ct)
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
        return (guild, guild.Members.First(member => member.ProfileId == callerId));
    }

    /// <summary>The guild's players for <paramref name="hashes"/>, recording any a hit names that is missing so every
    /// hit has a player id.</summary>
    public static Task<IReadOnlyDictionary<string, GuildRaidPlayerRef>> PlayersAsync(
        PlannerDbContext db, GuildPlayerRegistry registry, Context context,
        IReadOnlyCollection<(TacticusUserIdHash Hash, string? Suffix)> hashes, CancellationToken ct) =>
        PlayersAsync(db, registry, context.Guild, context.Caller, hashes, ct);

    /// <inheritdoc cref="PlayersAsync(PlannerDbContext, GuildPlayerRegistry, Context, IReadOnlyCollection{ValueTuple{TacticusUserIdHash, string}}, CancellationToken)"/>
    public static async Task<IReadOnlyDictionary<string, GuildRaidPlayerRef>> PlayersAsync(
        PlannerDbContext db, GuildPlayerRegistry registry, Guild guild, GuildMember caller,
        IReadOnlyCollection<(TacticusUserIdHash Hash, string? Suffix)> hashes, CancellationToken ct)
    {
        var players = await db.GuildPlayers.AsNoTracking().Where(player => player.GuildId == guild.Id).ToListAsync(ct);
        var known = players.Select(player => GuildClaimEvaluator.Key(player.TacticusUserIdHash)).ToHashSet(StringComparer.Ordinal);
        var missing = hashes.Where(entry => !known.Contains(GuildClaimEvaluator.Key(entry.Hash))).ToList();
        if (missing.Count > 0)
        {
            await registry.AddAsync(guild.Id, missing, ct);
            players = await db.GuildPlayers.AsNoTracking().Where(player => player.GuildId == guild.Id).ToListAsync(ct);
        }

        return GuildRaidPlayers.Resolve(players, guild.Members, caller.TacticusUserIdHash);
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

/// <param name="Filter">The applied filter, with the defaults resolved.</param>
public sealed record GuildRaidHitsResponse(int Season, GuildRaidSummaryFilter Filter, IReadOnlyList<GuildRaidHit> Hits);

public sealed class GuildRaidHitsRequest : GuildRaidFilterRequest;

public sealed class GetGuildRaidHitsEndpoint : Endpoint<GuildRaidHitsRequest, GuildRaidHitsResponse>
{
    public override void Configure()
    {
        Get("guild/raid/seasons/{season}/hits");
        Summary(summary =>
        {
            summary.Summary = "Lists a stored raid season's hits in a filter, as far as the caller's raid access allows.";
            summary.Description = "Takes the summary's filter, with the same defaults. WholeGuild: every hit in the "
                + "filter. Own and OwnAndAggregates: the caller's own. A WholeGuild caller can exclude players. Completion order. Never calls the Tacticus API and "
                + "returns no hash, full Tacticus user id or profile id.";
            summary.Response<GuildRaidHitsResponse>(StatusCodes.Status200OK, "The season's hits in the filter.");
            summary.Response(StatusCodes.Status400BadRequest, "A filter value is unknown, a boss pick or an excluded player is malformed, or a caller below WholeGuild excluded players.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden, "guildRaidAccessDenied: GuildAggregates or None.");
            summary.Response(StatusCodes.Status404NotFound,
                "The profile is not provisioned, or guildRaidSeasonNotFound: the guild stored no such season.");
            summary.Response(StatusCodes.Status409Conflict,
                "guildNotLinked: no registered guild is linked to the caller; or guildRaidSeasonSummarized: only the "
                + "season's summary is stored, not its hits.");
        });
    }

    public override async Task HandleAsync(GuildRaidHitsRequest req, CancellationToken ct)
    {
        if (!GuildRaidFilterQuery.TryParseSeason(req.Season, out var seasonNumber))
        {
            AddError(request => request.Season, GuildRaidFilterQuery.MalformedSeasonMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (!GuildRaidFilterQuery.TryParseBosses(req.Bosses, out var picks))
        {
            AddError(request => request.Bosses!, GuildRaidFilterQuery.MalformedBossesMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (!GuildRaidFilterQuery.HasKnownValues(req))
        {
            AddError(GuildRaidFilterQuery.UnknownFilterMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (!GuildRaidFilterQuery.TryParseExcludedPlayers(req.ExcludedPlayers, out var excludedPlayers))
        {
            AddError(request => request.ExcludedPlayers!, GuildRaidFilterQuery.MalformedExcludedPlayersMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveAsync(
                this, db, ProcessorState<CurrentUserState>().ProfileId, seasonNumber,
                GuildRaidAccessPolicy.ReadsOwn, ct) is not { } context)
        {
            return;
        }

        if (!GuildRaidFilterQuery.AllowsExclusion(context.Access, excludedPlayers))
        {
            AddError(request => request.ExcludedPlayers!, GuildRaidFilterQuery.ExcludedPlayersNotAllowedMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        if (context.Season.Detail == GuildRaidSeasonDetail.Summary)
        {
            await this.SendProblemAsync(
                StatusCodes.Status409Conflict, ct, "Only this season's summary is kept, not its hits.",
                GuildRaidReadAccess.SeasonSummarizedIssueCode);
            return;
        }

        // The whole season decides each hit's boss and the automatic default; the level then narrows the rows.
        var season = await db.GuildRaidAttacks.AsNoTracking()
            .Where(attack => attack.GuildRaidSeasonId == context.Season.Id)
            .OrderBy(attack => attack.CompletedAt)
            .ToListAsync(ct);
        var catalogSeason = GuildRaidFilterQuery.CatalogSeason(Resolve<IGameCatalogProvider>(), context.Season);
        var bossOf = GuildRaidBosses.BossOf(season, catalogSeason);
        var filter = GuildRaidFilterQuery.Resolve(req, picks, excludedPlayers, GuildRaidBosses.Automatic(season, bossOf));
        var callerKey = context.Caller.TacticusUserIdHash is { } callerHash ? GuildClaimEvaluator.Key(callerHash) : null;
        var visible = season.Where(attack => context.Access == GuildRaidAccess.WholeGuild
                || (callerKey is not null && GuildClaimEvaluator.Key(attack.TacticusUserIdHash) == callerKey))
            .ToList();
        // Every visible hit's player, so the exclusion can match on the guild player id.
        var players = await GuildRaidReadAccess.PlayersAsync(
            db, Resolve<GuildPlayerRegistry>(), context,
            [.. visible.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)).Distinct()], ct);
        var attacks = visible.Where(GuildRaidSummaryCalculator.Matcher(
                filter, bossOf, attack => players[GuildClaimEvaluator.Key(attack.TacticusUserIdHash)].PlayerId))
            .ToList();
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

        await Send.OkAsync(new GuildRaidHitsResponse(context.Season.SeasonNumber, filter, hits), ct);
    }
}
