using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Refit;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>How loading a past season went.</summary>
public abstract record GuildRaidSeasonLoadResult
{
    private GuildRaidSeasonLoadResult()
    {
    }

    /// <summary>The season is stored now, by this load or an earlier one.</summary>
    public sealed record Stored(int Season, bool Final, GuildRaidSeasonDetail Detail) : GuildRaidSeasonLoadResult;

    /// <summary>Tacticus does not serve the season, or served it without entries.</summary>
    /// <param name="Countable">A 404, which counts toward the floor when the caller counts it; an answer without
    /// entries has set the floor already.</param>
    public sealed record NotFound(bool Countable = false) : GuildRaidSeasonLoadResult;

    /// <summary>Tacticus answered for another season, or with nothing readable.</summary>
    public sealed record Unreadable : GuildRaidSeasonLoadResult;

    /// <summary>Tacticus refused the guild's stored key.</summary>
    public sealed record KeyRejected : GuildRaidSeasonLoadResult;

    /// <summary>Tacticus could not be reached.</summary>
    public sealed record Unavailable : GuildRaidSeasonLoadResult;
}

/// <summary>
/// Loads a past season from Tacticus and stores only its summary (spec: guild-raid-season-history, "A past season can
/// be loaded as a summary"). It never changes a stored season, the live observation, the ended season or the refresh
/// cooldown: it inserts one season and its rows, and moves only the history miss and floor.
/// </summary>
public sealed partial class GuildRaidSeasonLoader(
    PlannerDbContext db,
    GuildRaidPastSeasonReader reader,
    IGameCatalogProvider catalogProvider,
    GuildPlayerRegistry playerRegistry,
    TimeProvider timeProvider,
    ILogger<GuildRaidSeasonLoader> logger)
{
    /// <summary>How many 404s for the same season set the floor.</summary>
    public const int MaxMisses = 3;

    /// <summary>Loads the season. A 404 is answered <see cref="GuildRaidSeasonLoadResult.NotFound"/> with
    /// <c>Countable</c> and is not counted here: <see cref="GuildRaidSeasonLoadCoordinator"/> counts it for the callers
    /// that count it, once per upstream read.</summary>
    public async Task<GuildRaidSeasonLoadResult> LoadAsync(
        GuildId guildId, string guildApiToken, int seasonNumber, CancellationToken ct)
    {
        GuildRaidPastSeasonRead read;
        try
        {
            read = await reader.ReadAsync(guildId, guildApiToken, seasonNumber, ct);
        }
        catch (ApiException exception) when ((int)exception.StatusCode is 400 or 401 or 403)
        {
            return new GuildRaidSeasonLoadResult.KeyRejected();
        }
        catch (Exception exception) when (exception is ApiExceptionBase or HttpRequestException or TaskCanceledException
            && !ct.IsCancellationRequested)
        {
            LogUpstreamUnavailable(logger, guildId, seasonNumber, exception.GetType().Name);
            return new GuildRaidSeasonLoadResult.Unavailable();
        }

        switch (read.Outcome)
        {
            case GuildRaidPastSeasonOutcome.NotFound:
                return new GuildRaidSeasonLoadResult.NotFound(Countable: true);
            case GuildRaidPastSeasonOutcome.Unreadable:
                return new GuildRaidSeasonLoadResult.Unreadable();
        }

        if (read.Attacks.Count == 0)
        {
            // Every entry malformed is not "no entries": the season exists but cannot be read.
            if (read.Skipped > 0)
            {
                return new GuildRaidSeasonLoadResult.Unreadable();
            }

            await SetFloorAsync(guildId, seasonNumber, ct);
            return new GuildRaidSeasonLoadResult.NotFound();
        }

        var stored = await StoreAsync(guildId, read, ct);

        // After the commit and best effort, as on a live refresh: idempotent, and it must not undo the stored season.
        try
        {
            await playerRegistry.AddAsync(
                guildId, read.Attacks.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)), ct);
        }
        catch (DbException exception)
        {
            LogPlayersNotRecorded(logger, exception, guildId, seasonNumber);
        }

        return stored;
    }

    private async Task<GuildRaidSeasonLoadResult.Stored> StoreAsync(
        GuildId guildId, GuildRaidPastSeasonRead read, CancellationToken ct)
    {
        var catalogSeason = catalogProvider.Current.RaidBossesView.Seasons.GetValueOrDefault(read.SeasonConfigId!);
        var rows = GuildRaidSeasonSummaryBuilder.Build(read.Attacks, GuildRaidBosses.BossOf(read.Attacks, catalogSeason));
        var now = timeProvider.GetUtcNow();
        var season = new GuildRaidSeason
        {
            Id = GuildRaidSeasonId.From(Guid.CreateVersion7()),
            GuildId = guildId,
            SeasonNumber = read.SeasonNumber,
            SeasonConfigId = read.SeasonConfigId!,
            ObservedAt = now,
            FinalizedAt = now,
            Detail = GuildRaidSeasonDetail.Summary,
            Source = GuildRaidSeasonSource.Loaded,
            SummaryLoops = GuildRaidSeasonSummaryBuilder.Loops(read.Attacks),
        };
        foreach (var row in rows)
        {
            row.GuildRaidSeasonId = season.Id;
            season.SummaryRows.Add(row);
        }

        db.ChangeTracker.Clear();
        db.GuildRaidSeasons.Add(season);
        try
        {
            await db.SaveChangesAsync(ct);
            LogSeasonLoaded(logger, guildId, read.SeasonNumber, read.Attacks.Count, read.Skipped, rows.Count);
        }
        catch (DbUpdateException)
        {
            // Another instance stored the season first: the unique (guild, season) index decides, and its row answers.
            db.ChangeTracker.Clear();
        }

        var saved = await db.GuildRaidSeasons.AsNoTracking()
            .Where(entity => entity.GuildId == guildId && entity.SeasonNumber == read.SeasonNumber)
            .Select(entity => new { Final = entity.FinalizedAt != null, entity.Detail })
            .SingleAsync(ct);
        return new GuildRaidSeasonLoadResult.Stored(read.SeasonNumber, saved.Final, saved.Detail);
    }

    /// <summary>Counts a 404; the <see cref="MaxMisses"/>th in a row for the same season sets the floor. Nothing is
    /// counted for a guild without a sync state, which no guild with a stored season lacks.</summary>
    public async Task RecordMissAsync(GuildId guildId, int seasonNumber, CancellationToken ct)
    {
        var state = db.GuildRaidSyncStates.Where(entity => entity.GuildId == guildId);
        await state.ExecuteUpdateAsync(setters => setters
            .SetProperty(entity => entity.HistoryMissCount,
                entity => entity.HistoryMissSeason == seasonNumber ? entity.HistoryMissCount + 1 : 1)
            .SetProperty(entity => entity.HistoryMissSeason, seasonNumber), ct);
        if (await state.AnyAsync(entity => entity.HistoryMissSeason == seasonNumber && entity.HistoryMissCount >= MaxMisses, ct))
        {
            await SetFloorAsync(guildId, seasonNumber, ct);
        }
    }

    private async Task SetFloorAsync(GuildId guildId, int seasonNumber, CancellationToken ct)
    {
        await db.GuildRaidSyncStates
            .Where(entity => entity.GuildId == guildId && (entity.HistoryFloor == null || entity.HistoryFloor < seasonNumber))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entity => entity.HistoryFloor, seasonNumber)
                .SetProperty(entity => entity.HistoryMissSeason, (int?)null)
                .SetProperty(entity => entity.HistoryMissCount, 0), ct);
        LogFloorSet(logger, guildId, seasonNumber);
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Guild Raid season {SeasonNumber} of guild {GuildId} was loaded: {HitCount} hits, {SkippedCount} skipped, {RowCount} summary rows."
    )]
    private static partial void LogSeasonLoaded(
        ILogger logger, GuildId guildId, int seasonNumber, int hitCount, int skippedCount, int rowCount);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Guild {GuildId} reached the bottom of its Guild Raid history at season {SeasonNumber}."
    )]
    private static partial void LogFloorSet(ILogger logger, GuildId guildId, int seasonNumber);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "Loading Guild Raid season {SeasonNumber} of guild {GuildId} failed upstream ({ErrorType})."
    )]
    private static partial void LogUpstreamUnavailable(ILogger logger, GuildId guildId, int seasonNumber, string errorType);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Warning,
        Message = "The players of loaded Guild Raid season {SeasonNumber} of guild {GuildId} could not be recorded."
    )]
    private static partial void LogPlayersNotRecorded(ILogger logger, Exception exception, GuildId guildId, int seasonNumber);
}

/// <summary>
/// De-duplicates concurrent loads of the same season of a guild into one upstream read, as
/// <see cref="GuildRaidRefreshCoordinator"/> does for refreshes: the shared load runs in its own scope and cancellation.
/// </summary>
public sealed class GuildRaidSeasonLoadCoordinator(IServiceScopeFactory scopeFactory)
{
    private readonly ConcurrentDictionary<(Guid Guild, int Season), Flight> flights = new();

    /// <param name="countMiss">Whether a 404 counts toward the floor for this caller. A history load counts only its
    /// first 404, the newest, so repeated history loads all count the same season, as single loads of it would. A read
    /// shared by several callers counts once, when any of them counts it, and every counting caller returns only once
    /// that count is stored, so a history load reads the next season against the updated floor.</param>
    public async Task<GuildRaidSeasonLoadResult> LoadAsync(
        GuildId guildId, string guildApiToken, int seasonNumber, CancellationToken ct, bool countMiss = true)
    {
        var key = (guildId.Value, seasonNumber);
        var flight = flights.GetOrAdd(key, _ => new Flight(
            new Lazy<Task<GuildRaidSeasonLoadResult>>(
                () => RunAndRemoveAsync(key, guildId, guildApiToken, seasonNumber),
                LazyThreadSafetyMode.ExecutionAndPublication)));
        var result = await flight.Load.Value.WaitAsync(ct);
        if (countMiss && result is GuildRaidSeasonLoadResult.NotFound { Countable: true })
        {
            await flight.RecordMissOnce(() => RecordMissAsync(guildId, seasonNumber)).WaitAsync(ct);
        }

        return result;
    }

    private async Task RecordMissAsync(GuildId guildId, int seasonNumber)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GuildRaidSeasonLoader>()
            .RecordMissAsync(guildId, seasonNumber, CancellationToken.None);
    }

    private async Task<GuildRaidSeasonLoadResult> RunAndRemoveAsync(
        (Guid, int) key, GuildId guildId, string guildApiToken, int seasonNumber)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<GuildRaidSeasonLoader>()
                .LoadAsync(guildId, guildApiToken, seasonNumber, CancellationToken.None);
        }
        finally
        {
            flights.TryRemove(key, out _);
        }
    }

    /// <summary>One shared upstream read, and the one write of its 404's count.</summary>
    private sealed class Flight(Lazy<Task<GuildRaidSeasonLoadResult>> load)
    {
        private readonly Lock gate = new();
        private Task? missRecorded;

        public Lazy<Task<GuildRaidSeasonLoadResult>> Load { get; } = load;

        /// <summary>Starts the write for the first counting caller; every counting caller gets the same task.</summary>
        public Task RecordMissOnce(Func<Task> record)
        {
            lock (gate)
            {
                return missRecorded ??= record();
            }
        }
    }
}
