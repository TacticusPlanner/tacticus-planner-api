using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Refit;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;
using TacticusPlanner.Persistence;
using TacticusPlanner.Persistence.Encryption;
using TacticusPlanner.TacticusApi;
using TacticusPlanner.TacticusApi.Models.GuildRaid;

namespace TacticusPlanner.Api.Features.Guilds;

public sealed partial class GuildRaidStatusService(
    PlannerDbContext db,
    ITacticusApi tacticusApi,
    IColumnHashService hashService,
    IGameCatalogProvider catalogProvider,
    GuildRaidRefreshCoordinator coordinator,
    GuildRaidEndedSeasonService endedSeasons,
    GuildRosterRefreshService rosterRefresh,
    GuildPlayerRegistry playerRegistry,
    TimeProvider timeProvider,
    ILogger<GuildRaidStatusService> logger)
{
    public static readonly TimeSpan CooldownWindow = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Pure read: returns the latest persisted observation and never calls upstream. An observation today's catalog
    /// can't project counts as never observed: clients answer that with a refresh, which replaces it.
    /// </summary>
    public async Task<GuildRaidRefreshResult> GetAsync(Guild guild, CancellationToken ct)
    {
        var retained = await LoadRetainedAsync(guild.Id, ct);
        if (retained?.SyncState.ObservedAt is not { } observedAt)
        {
            return new GuildRaidRefreshResult.NeverObserved();
        }

        return TryProjectRetained(retained, guild, FreshnessOf(retained.SyncState, observedAt))
            ?? (GuildRaidRefreshResult)new GuildRaidRefreshResult.NeverObserved();
    }

    /// <summary>
    /// Performs (or reuses, within the per-guild cooldown) an upstream refresh and returns the resulting status.
    /// Dispatches through <see cref="GuildRaidRefreshCoordinator"/> so concurrent callers for the same guild
    /// join one shared, request-independent operation instead of racing the cooldown check individually.
    /// </summary>
    public Task<GuildRaidRefreshResult> RefreshAsync(Guild guild, CancellationToken ct) =>
        coordinator.RunAsync(guild, ct);

    /// <summary>
    /// The actual refresh operation, invoked by <see cref="GuildRaidRefreshCoordinator"/> inside its own
    /// isolated scope. The cooldown check is evaluated here — inside the shared flight — rather than by each
    /// caller beforehand, so a caller cannot observe a cooldown window opened by another caller's
    /// still-in-flight attempt and short-circuit instead of joining it.
    /// </summary>
    internal async Task<GuildRaidRefreshResult> RefreshCoreAsync(Guild guild, CancellationToken ct)
    {
        var retained = await LoadRetainedAsync(guild.Id, ct);
        var now = timeProvider.GetUtcNow();
        if (retained is not null && now - retained.SyncState.LastAttemptedAt < CooldownWindow)
        {
            return retained.SyncState.ObservedAt is not { } observedAt
                ? new GuildRaidRefreshResult.Unavailable(
                    "A Guild Raid refresh was attempted less than a minute ago and has not produced a status yet. Retry shortly.")
                : ProjectRetainedOrUnavailable(retained, guild, FreshnessOf(retained.SyncState, observedAt));
        }

        return await DoRefreshAsync(guild, retained, ct);
    }

    private static GuildRaidFreshness FreshnessOf(GuildRaidSyncState syncState, DateTimeOffset observedAt) =>
        syncState.LastAttemptedAt <= observedAt ? GuildRaidFreshness.Fresh : GuildRaidFreshness.Stale;

    private async Task<GuildRaidRefreshResult> DoRefreshAsync(
        Guild guild,
        RetainedObservation? retained,
        CancellationToken ct)
    {
        var attemptedAt = timeProvider.GetUtcNow();
        await RecordAttemptAsync(guild.Id, attemptedAt, ct);

        GuildRaidResponse response;
        try
        {
            response = await tacticusApi.GetGuildRaidsAsync(guild.GuildApiToken!, ct);
        }
        catch (ApiException exception) when ((int)exception.StatusCode is 404)
        {
            // The Tacticus API answers 404 when the key's owner is not in a guild: the key itself was accepted.
            LogKeyOwnerNotInGuild(logger, guild.Id);
            return new GuildRaidRefreshResult.Rejected(
                "The player who owns the stored Guild API key is no longer in a guild.",
                GuildRaidRefreshResult.KeyOwnerNotInGuildIssueCode);
        }
        catch (ApiException exception) when ((int)exception.StatusCode is 400 or 401 or 403)
        {
            LogTokenRejected(logger, guild.Id, (int)exception.StatusCode);
            return new GuildRaidRefreshResult.Rejected(
                "Tacticus didn't accept the stored Guild API key. It was revoked or replaced in the game, or it lacks "
                    + "the Guild Raid scope. A Leader or Co-Leader needs to save a new key with the Guild and Guild Raid scopes.",
                GuildRaidRefreshResult.TokenRejectedIssueCode);
        }
        catch (Exception exception) when (exception is ApiExceptionBase or HttpRequestException or TaskCanceledException)
        {
            LogUpstreamUnavailable(logger, exception, guild.Id);
            return retained?.SyncState.ObservedAt is null
                ? new GuildRaidRefreshResult.Unavailable("The Tacticus Guild Raid API is currently unavailable.")
                : ProjectRetainedOrUnavailable(retained, guild, GuildRaidFreshness.Stale);
        }

        try
        {
            var persisted = await PersistAsync(guild.Id, response, attemptedAt, ct);
            // Projected first: the ended-season read clears the change tracker. An observation that can't be projected
            // is saved all the same, so the follow-ups still run.
            var result = ProjectFresh(persisted, guild);
            await RunFollowUpsAsync(guild, persisted.SyncState.ActiveSeasonId is not null, ct);
            return result;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var converged = await LoadRetainedAsync(guild.Id, ct);
            return converged?.SyncState.ObservedAt is not { } convergedObservedAt
                ? new GuildRaidRefreshResult.Unavailable("The Guild Raid observation could not be persisted.")
                : ProjectRetainedOrUnavailable(converged, guild, FreshnessOf(converged.SyncState, convergedObservedAt));
        }
        catch (InvalidOperationException exception)
        {
            LogObservationRejected(logger, exception, guild.Id);
            return new GuildRaidRefreshResult.Rejected(exception.Message);
        }
    }

    /// <summary>
    /// Work due at most once per season or day, inside the shared operation so joined callers wait for it. Each step
    /// contains its own failures: none may change or fail the refresh that already succeeded.
    /// </summary>
    private async Task RunFollowUpsAsync(Guild guild, bool seasonActive, CancellationToken ct)
    {
        if (seasonActive)
        {
            await endedSeasons.ReadIfDueAsync(guild.Id, guild.GuildApiToken!, ct);
        }

        await rosterRefresh.RunIfDueAsync(guild.Id, ct);
    }

    /// <summary>
    /// Records that a refresh was attempted, independent of its outcome, so the cooldown reflects failed attempts too.
    /// </summary>
    private async Task RecordAttemptAsync(GuildId guildId, DateTimeOffset attemptedAt, CancellationToken ct)
    {
        var state = await db.GuildRaidSyncStates.FirstOrDefaultAsync(entity => entity.GuildId == guildId, ct);
        if (state is null)
        {
            state = new GuildRaidSyncState
            {
                GuildId = guildId,
                State = GuildRaidObservationState.NoActiveSeason,
                LastAttemptedAt = attemptedAt,
            };
            db.GuildRaidSyncStates.Add(state);
        }
        else
        {
            state.LastAttemptedAt = attemptedAt;
        }

        await db.SaveChangesAsync(ct);
    }

    private GuildRaidRefreshResult ProjectFresh(RetainedObservation persisted, Guild guild)
    {
        try
        {
            return Project(persisted, guild, GuildRaidFreshness.Fresh);
        }
        catch (InvalidOperationException exception)
        {
            LogObservationRejected(logger, exception, guild.Id);
            return new GuildRaidRefreshResult.Rejected(exception.Message);
        }
    }

    private GuildRaidRefreshResult ProjectRetainedOrUnavailable(
        RetainedObservation retained,
        Guild guild,
        GuildRaidFreshness freshness) =>
        TryProjectRetained(retained, guild, freshness)
            ?? (GuildRaidRefreshResult)new GuildRaidRefreshResult.Unavailable(
                "The saved Guild Raid status is outdated and could not be refreshed yet. Retry shortly.");

    /// <summary>
    /// Null when the retained observation no longer fits the catalog, which happens when a game update changes the
    /// season configs: only a refresh can replace it.
    /// </summary>
    private GuildRaidRefreshResult.Success? TryProjectRetained(
        RetainedObservation retained,
        Guild guild,
        GuildRaidFreshness freshness)
    {
        try
        {
            return Project(retained, guild, freshness);
        }
        catch (InvalidOperationException exception)
        {
            LogRetainedObservationOutdated(logger, exception, guild.Id);
            return null;
        }
    }

    /// <exception cref="InvalidOperationException">The observation doesn't fit the current catalog.</exception>
    private GuildRaidRefreshResult.Success Project(
        RetainedObservation observation,
        Guild guild,
        GuildRaidFreshness freshness) =>
        new(GuildRaidStatusProjector.Project(
            observation.SyncState,
            observation.Season,
            catalogProvider.Current,
            guild.LastSyncSucceededAt!.Value,
            freshness));

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "The Tacticus API rejected the Guild API token of guild {GuildId} with status {StatusCode}."
    )]
    private static partial void LogTokenRejected(ILogger logger, GuildId guildId, int statusCode);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Warning,
        Message = "The Tacticus API reported that the owner of guild {GuildId}'s Guild API key is not in a guild."
    )]
    private static partial void LogKeyOwnerNotInGuild(ILogger logger, GuildId guildId);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "The Tacticus Guild Raid API was unavailable for guild {GuildId}."
    )]
    private static partial void LogUpstreamUnavailable(ILogger logger, Exception exception, GuildId guildId);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "The Guild Raid observation of guild {GuildId} could not be persisted or projected."
    )]
    private static partial void LogObservationRejected(ILogger logger, Exception exception, GuildId guildId);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Warning,
        Message = "The retained Guild Raid observation of guild {GuildId} no longer fits the game catalog; a refresh replaces it."
    )]
    private static partial void LogRetainedObservationOutdated(ILogger logger, Exception exception, GuildId guildId);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Warning,
        Message = "The players of guild {GuildId}'s Guild Raid hits could not be recorded; the next save retries."
    )]
    private static partial void LogPlayersNotRecorded(ILogger logger, Exception exception, GuildId guildId);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Warning,
        Message = "Skipped {SkippedCount} of {HitCount} Guild Raid hits of guild {GuildId}: they don't fit season config {SeasonConfigId}."
    )]
    private static partial void LogHitsSkipped(
        ILogger logger, int skippedCount, int hitCount, GuildId guildId, string seasonConfigId);

    private async Task<RetainedObservation?> LoadRetainedAsync(GuildId guildId, CancellationToken ct)
    {
        var state = await db.GuildRaidSyncStates.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.GuildId == guildId, ct);
        if (state is null)
        {
            return null;
        }

        GuildRaidSeason? season = null;
        if (state.ActiveSeasonId is { } seasonId)
        {
            season = await db.GuildRaidSeasons.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == seasonId, ct);
            if (season is not null)
            {
                foreach (var attack in await LoadProjectedAttacksAsync(season, ct))
                {
                    season.Attacks.Add(attack);
                }
            }
        }

        return new RetainedObservation(state, season);
    }

    /// <summary>
    /// The attacks <see cref="GuildRaidStatusProjector"/> actually reads, instead of the whole season: the latest
    /// boss attack that fits the season config (current position), the latest such defeated one (observation cutoff),
    /// and the latest attack after that cutoff for every encounter identity, so a busy encounter can never hide a sparse one. Ties on
    /// <c>CompletedAt</c> resolve by id, and the result is ordered the same way, so the projection equals the
    /// one over the full retained season.
    /// </summary>
    private async Task<List<GuildRaidAttack>> LoadProjectedAttacksAsync(GuildRaidSeason season, CancellationToken ct)
    {
        var attacks = db.GuildRaidAttacks.AsNoTracking().Where(attack => attack.GuildRaidSeasonId == season.Id);
        var bossAttacks = attacks.Where(attack => attack.EncounterType == GuildRaidEncounterType.Boss);
        var latestBoss = await LatestFittingBossAsync(bossAttacks, season.SeasonConfigId, ct);
        var latestDefeated = latestBoss is { RemainingHp: 0 }
            ? latestBoss
            : await LatestFittingBossAsync(
                bossAttacks.Where(attack => attack.RemainingHp == 0), season.SeasonConfigId, ct);
        DateTimeOffset? cutoff = latestDefeated?.CompletedAt;

        var latestPerEncounter = await attacks
            .Where(attack => cutoff == null || attack.CompletedAt > cutoff)
            .GroupBy(attack => new { attack.Tier, attack.Set, attack.EncounterIndex, attack.UnitSetId })
            .Select(group => group
                .OrderByDescending(attack => attack.CompletedAt).ThenByDescending(attack => attack.Id)
                .First())
            .ToListAsync(ct);

        return new[] { latestBoss, latestDefeated }.OfType<GuildRaidAttack>()
            .Concat(latestPerEncounter)
            .DistinctBy(attack => attack.Id)
            .OrderBy(attack => attack.CompletedAt).ThenBy(attack => attack.Id)
            .ToList();
    }

    /// <summary>
    /// The latest boss attack that fits the season config, or the latest of all when none does, so that the
    /// projection sees there were hits. Reads one row per boss position, never the whole season.
    /// </summary>
    private async Task<GuildRaidAttack?> LatestFittingBossAsync(
        IQueryable<GuildRaidAttack> bossAttacks,
        string seasonConfigId,
        CancellationToken ct)
    {
        var latestPerPosition = await bossAttacks
            .GroupBy(attack => new { attack.Difficulty, attack.Set, attack.EncounterIndex, attack.UnitSetId })
            .Select(group => group
                .OrderByDescending(attack => attack.CompletedAt).ThenByDescending(attack => attack.Id)
                .First())
            .ToListAsync(ct);
        var latestFirst = latestPerPosition
            .OrderByDescending(attack => attack.CompletedAt).ThenByDescending(attack => attack.Id)
            .ToList();
        var fitting = catalogProvider.Current.RaidBossesView.Seasons.TryGetValue(seasonConfigId, out var config)
            ? latestFirst.FirstOrDefault(attack => GuildRaidStatusProjector.FitsConfig(config, attack))
            : null;
        return fitting ?? latestFirst.FirstOrDefault();
    }

    private async Task<RetainedObservation> PersistAsync(
        GuildId guildId,
        GuildRaidResponse response,
        DateTimeOffset observedAt,
        CancellationToken ct)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        var persisted = await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var observation = await PersistCoreAsync(guildId, response, observedAt, ct);
            await transaction.CommitAsync(ct);
            return observation;
        });

        // After the commit and best effort: idempotent, so a failure only waits for the next save, and it must not
        // roll back the observation and its hits.
        if (persisted.Season is { } season)
        {
            try
            {
                await playerRegistry.AddAsync(
                    guildId,
                    season.Attacks.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)),
                    ct);
            }
            catch (DbException exception)
            {
                LogPlayersNotRecorded(logger, exception, guildId);
            }
        }

        return persisted;
    }

    private async Task<RetainedObservation> PersistCoreAsync(
        GuildId guildId,
        GuildRaidResponse response,
        DateTimeOffset observedAt,
        CancellationToken ct)
    {
        var state = await db.GuildRaidSyncStates.FirstOrDefaultAsync(entity => entity.GuildId == guildId, ct);
        state ??= new GuildRaidSyncState { GuildId = guildId, State = GuildRaidObservationState.NoActiveSeason };
        if (db.Entry(state).State == EntityState.Detached)
        {
            db.GuildRaidSyncStates.Add(state);
        }

        state.ObservedAt = observedAt;
        state.LastAttemptedAt = observedAt;
        if (response.Season <= 0 || string.IsNullOrWhiteSpace(response.SeasonConfigId))
        {
            state.State = GuildRaidObservationState.NoActiveSeason;
            state.ActiveSeasonId = null;
            await db.SaveChangesAsync(ct);
            return new RetainedObservation(state, null);
        }

        if (!catalogProvider.Current.RaidBossesView.Seasons.TryGetValue(response.SeasonConfigId, out var config))
        {
            throw new InvalidOperationException(
                $"The Tacticus API returned unknown Guild Raid config '{response.SeasonConfigId}'.");
        }

        // Attack units are inline jsonb on each attack: loaded with it, never queried on their own.
        var season = await db.GuildRaidSeasons.Include(entity => entity.Attacks)
            .FirstOrDefaultAsync(entity => entity.GuildId == guildId && entity.SeasonNumber == response.Season, ct);
        season ??= new GuildRaidSeason
        {
            Id = GuildRaidSeasonId.From(Guid.CreateVersion7()),
            GuildId = guildId,
            SeasonNumber = response.Season,
            SeasonConfigId = response.SeasonConfigId,
        };
        if (db.Entry(season).State == EntityState.Detached)
        {
            db.GuildRaidSeasons.Add(season);
            await MarkEndedSeasonAsync(state, guildId, response.Season, ct);
        }
        season.SeasonConfigId = response.SeasonConfigId;
        season.ObservedAt = observedAt;

        var existingAttacks = season.Attacks.ToDictionary(attack => attack.ContentHash, StringComparer.Ordinal);
        var skipped = 0;
        var fittingBossHits = 0;
        string? skippedBoss = null;
        foreach (var entry in response.Entries)
        {
            GuildRaidEntryNormalizer.Validate(entry);
            var contentHash = GuildRaidEntryNormalizer.BuildContentHash(entry);
            var (unitSetId, explicitProgressionIndex) = GuildRaidEntryNormalizer.ParseUnitId(entry.UnitId);
            if (ResolveProgressionIndex(config, entry, unitSetId, explicitProgressionIndex) is not { } progressionIndex)
            {
                // Made before a game update moved this encounter. The ended-season read stores it later from its own data.
                skipped++;
                skippedBoss = entry.EncounterType == EncounterType.Boss ? unitSetId : skippedBoss;
                continue;
            }

            fittingBossHits += entry.EncounterType == EncounterType.Boss ? 1 : 0;
            if (existingAttacks.TryGetValue(contentHash, out var existingAttack))
            {
                existingAttack.ProgressionIndex = progressionIndex;
                existingAttack.TacticusUserIdSuffix ??= GuildRaidEntryNormalizer.UserIdSuffix(entry.UserId);
                continue;
            }

            var attack = GuildRaidEntryNormalizer.BuildAttack(
                entry, unitSetId, progressionIndex, contentHash, hashService);
            season.Attacks.Add(attack);
            existingAttacks.Add(contentHash, attack);
        }

        if (skipped > 0)
        {
            LogHitsSkipped(logger, skipped, response.Entries.Count, guildId, response.SeasonConfigId);
        }

        if (skippedBoss is not null && fittingBossHits == 0)
        {
            // Saving it would show the raid at its first boss.
            throw new InvalidOperationException(
                $"No Guild Raid boss hit the Tacticus API returned fits the season config; the last one was on '{skippedBoss}'.");
        }

        state.State = GuildRaidObservationState.Active;
        state.ActiveSeasonId = season.Id;
        await db.SaveChangesAsync(ct);
        return new RetainedObservation(state, season);
    }

    /// <summary>
    /// On the first observation of a season, the latest earlier one the guild stored becomes its ended season, to be
    /// read once more by <see cref="GuildRaidEndedSeasonService"/>. Seasons the guild never stored are not read.
    /// </summary>
    private async Task MarkEndedSeasonAsync(GuildRaidSyncState state, GuildId guildId, int season, CancellationToken ct)
    {
        var ended = await db.GuildRaidSeasons.AsNoTracking()
            .Where(entity => entity.GuildId == guildId && entity.SeasonNumber < season)
            .OrderByDescending(entity => entity.SeasonNumber)
            .Select(entity => new { entity.SeasonNumber, entity.FinalizedAt })
            .FirstOrDefaultAsync(ct);
        state.EndedSeasonNumber = ended is { FinalizedAt: null } ? ended.SeasonNumber : null;
        state.EndedSeasonAttemptedAt = null;
        state.EndedSeasonNotFoundCount = 0;
    }

    /// <returns>Null when the season config doesn't have the hit's encounter at that position and progression.</returns>
    private static int? ResolveProgressionIndex(
        GameCatalogRaidBossSeasonView config,
        GuildRaidEntry entry,
        string unitSetId,
        int? explicitProgressionIndex)
    {
        // The API's Tier keeps counting up on every loop past Mythic (6 = Legendary again, 7 = Mythic, ...);
        // the season config's tiers are the rarities 0-5, so match on Rarity.
        var encounter = config.Tiers
            .Where(tier => tier.Tier == (int)entry.Rarity)
            .SelectMany(tier => tier.Sets)
            .Where(set => set.Set == entry.Set)
            .SelectMany(set => set.Encounters)
            .FirstOrDefault(candidate => candidate.EncounterIndex == entry.EncounterIndex
                && candidate.UnitSetId == unitSetId);
        return explicitProgressionIndex is null || explicitProgressionIndex == encounter?.ProgressionIndex
            ? encounter?.ProgressionIndex
            : null;
    }

    private sealed record RetainedObservation(GuildRaidSyncState SyncState, GuildRaidSeason? Season);
}

public abstract record GuildRaidRefreshResult
{
    /// <summary>Tells the client the stored key needs replacing (upstream 400/401/403). Answered as 422, not 502: the
    /// upstream worked and refused the key. Kept instead of <c>tacticusApiKeyForbidden</c> because clients key on it.</summary>
    public const string TokenRejectedIssueCode = "guildRaidTokenRejected";

    /// <summary>Tells the client the stored key's owner left the guild (upstream 404), so a key from a current member
    /// is needed. Clients that don't know it treat it as any other failed refresh.</summary>
    public const string KeyOwnerNotInGuildIssueCode = "guildRaidKeyOwnerNotInGuild";

    public sealed record Success(GuildRaidStatusResponse Response) : GuildRaidRefreshResult;
    public sealed record NeverObserved : GuildRaidRefreshResult;
    public sealed record Rejected(string Message, string? IssueCode = null) : GuildRaidRefreshResult;
    public sealed record Unavailable(string Message) : GuildRaidRefreshResult;
}
