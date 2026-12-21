using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Replaces the hits of a guild's oldest final season outside its two newest with summary rows (spec:
/// guild-raid-season-history, "Two seasons are kept in full"). Runs inside a refresh that already succeeded, one season
/// per refresh.
/// </summary>
public sealed partial class GuildRaidSeasonSummarizer(
    PlannerDbContext db,
    IGameCatalogProvider catalogProvider,
    TimeProvider timeProvider,
    ILogger<GuildRaidSeasonSummarizer> logger)
{
    /// <summary>How many of a guild's newest seasons, by number, keep their hits. Loaded seasons do not count.</summary>
    public const int FullSeasons = 2;

    /// <summary>
    /// Summarises one season when one is due. Never throws, except on cancellation: a failure here must not fail the
    /// refresh that called it, and rolls back, so the season keeps its hits.
    /// </summary>
    public async Task RunIfDueAsync(GuildId guildId, CancellationToken ct)
    {
        try
        {
            var observed = db.GuildRaidSeasons.AsNoTracking()
                .Where(season => season.GuildId == guildId && season.Source == GuildRaidSeasonSource.Observed);
            var kept = await observed.OrderByDescending(season => season.SeasonNumber)
                .Take(FullSeasons)
                .Select(season => season.Id)
                .ToListAsync(ct);
            var due = await observed
                .Where(season => season.Detail == GuildRaidSeasonDetail.Full
                    && season.FinalizedAt != null
                    && !kept.Contains(season.Id))
                .OrderBy(season => season.SeasonNumber)
                .Select(season => new { season.Id, season.SeasonNumber, season.SeasonConfigId })
                .FirstOrDefaultAsync(ct);
            if (due is null)
            {
                return;
            }

            var rows = 0;
            var summarised = false;
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);

                // The flip comes first and takes the row lock: a second summariser waits on it, then matches nothing.
                var now = timeProvider.GetUtcNow();
                summarised = await db.GuildRaidSeasons
                    .Where(season => season.Id == due.Id && season.Detail == GuildRaidSeasonDetail.Full)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(season => season.Detail, GuildRaidSeasonDetail.Summary)
                        .SetProperty(season => season.UpdatedAt, now), ct) > 0;
                if (!summarised)
                {
                    await transaction.RollbackAsync(ct);
                    return;
                }

                var attacks = await LoadAttacksAsync(due.Id, ct);
                var catalogSeason = catalogProvider.Current.RaidBossesView.Seasons.GetValueOrDefault(due.SeasonConfigId);
                var built = GuildRaidSeasonSummaryBuilder.Build(attacks, GuildRaidBosses.BossOf(attacks, catalogSeason));
                foreach (var row in built)
                {
                    row.GuildRaidSeasonId = due.Id;
                }

                db.GuildRaidSeasonSummaryRows.AddRange(built);
                await db.SaveChangesAsync(ct);
                var loops = GuildRaidSeasonSummaryBuilder.Loops(attacks);
                await db.GuildRaidSeasons.Where(season => season.Id == due.Id)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(season => season.SummaryLoops, loops), ct);
                // The units are jsonb on their hit, so they go with it.
                await db.GuildRaidAttacks.Where(attack => attack.GuildRaidSeasonId == due.Id).ExecuteDeleteAsync(ct);
                await transaction.CommitAsync(ct);
                rows = built.Count;
            });

            if (summarised)
            {
                LogSeasonSummarised(logger, guildId, due.SeasonNumber, rows);
            }
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            LogSummariseFailed(logger, guildId, exception.GetType().Name);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>The season's hits without their units, which a summary does not keep.</summary>
    // Whole hits: the rows need each hit's team and units, and the loops its time and HP.
    private Task<List<GuildRaidAttack>> LoadAttacksAsync(GuildRaidSeasonId seasonId, CancellationToken ct) =>
        db.GuildRaidAttacks.AsNoTracking()
            .Where(attack => attack.GuildRaidSeasonId == seasonId)
            .ToListAsync(ct);

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Guild Raid season {SeasonNumber} of guild {GuildId} was summarised into {RowCount} rows."
    )]
    private static partial void LogSeasonSummarised(ILogger logger, GuildId guildId, int seasonNumber, int rowCount);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Summarising a Guild Raid season of guild {GuildId} failed ({ErrorType}); its hits are kept."
    )]
    private static partial void LogSummariseFailed(ILogger logger, GuildId guildId, string errorType);
}
