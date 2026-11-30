using TacticusPlanner.Domain.PlayerData.Chunks;

namespace TacticusPlanner.Api.Features.PlayerData;

/// <summary>
/// What a sync needs to spot the Tacticus API serving battle attempts from a day that has already been reset. The
/// attempt counters carry no date, and until the player opens the game after the daily reset (00:00 UTC) the API
/// keeps returning the previous day's counters. Two signals give that away: the API fetched the player from the game
/// server before the reset (the response's <c>lastUpdatedOn</c>), or the counters are exactly the ones stored before
/// the reset (or already flagged stale). Any change in a counter after the reset means the game has rolled the day
/// over and the counters are today's.
/// </summary>
/// <param name="Attempts">The previously stored battle attempts; empty without a stored snapshot.</param>
/// <param name="FromPreviousDay">The stored attempts were synced before the last daily reset, or were already
/// flagged stale.</param>
/// <param name="LastResetAt">The most recent daily reset at the time of the sync.</param>
public sealed record BattleAttemptsBaseline(
    IReadOnlyList<BattleAttemptRecord> Attempts, bool FromPreviousDay, DateTimeOffset LastResetAt)
{
    /// <summary>The baseline for a profile's first sync: nothing stored to compare with.</summary>
    public static BattleAttemptsBaseline None(DateTimeOffset now) => new([], false, LastDailyResetAt(now));

    public static BattleAttemptsBaseline From(LiveProgressChunk stored, DateTimeOffset storedSyncedAt, DateTimeOffset now)
    {
        var lastResetAt = LastDailyResetAt(now);
        return new(stored.BattleAttempts, stored.BattleAttemptsStale || storedSyncedAt < lastResetAt, lastResetAt);
    }

    /// <summary>The most recent daily reset at or before <paramref name="now"/>: midnight UTC.</summary>
    public static DateTimeOffset LastDailyResetAt(DateTimeOffset now) => new(now.UtcDateTime.Date, TimeSpan.Zero);

    /// <summary>Whether <paramref name="attempts"/> are a previous day's counters: the Tacticus API last fetched the
    /// player before the reset (<paramref name="upstreamLastUpdatedOn"/>, unix seconds; 0 when unknown), or the stored
    /// attempts predate the reset and every counter is unchanged. No attempts at all is never stale.</summary>
    public bool IsStale(IReadOnlyCollection<BattleAttemptRecord> attempts, long upstreamLastUpdatedOn) =>
        attempts.Count > 0 && (FetchedBeforeReset(upstreamLastUpdatedOn) || ReplaysStored(attempts));

    private bool FetchedBeforeReset(long upstreamLastUpdatedOn) =>
        upstreamLastUpdatedOn > 0 && DateTimeOffset.FromUnixTimeSeconds(upstreamLastUpdatedOn) < LastResetAt;

    private bool ReplaysStored(IReadOnlyCollection<BattleAttemptRecord> attempts) =>
        FromPreviousDay && Counters(Attempts).SequenceEqual(Counters(attempts));

    private static IEnumerable<(string CampaignId, string Type, int BattleIndex, int AttemptsLeft, int AttemptsUsed)> Counters(
        IEnumerable<BattleAttemptRecord> attempts) =>
        attempts
            .Select(attempt => (attempt.TacticusCampaignId.Value, attempt.Type, attempt.BattleIndex, attempt.AttemptsLeft, attempt.AttemptsUsed))
            .OrderBy(counter => counter.Value, StringComparer.Ordinal)
            .ThenBy(counter => counter.Type, StringComparer.Ordinal)
            .ThenBy(counter => counter.BattleIndex);
}
