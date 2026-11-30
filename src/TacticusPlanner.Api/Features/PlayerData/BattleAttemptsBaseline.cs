using TacticusPlanner.Domain.PlayerData.Chunks;

namespace TacticusPlanner.Api.Features.PlayerData;

/// <summary>
/// The battle attempts the previous sync stored, used to spot the Tacticus API replaying a day that has
/// already been reset. The API's attempt counters carry no date, and until the player opens the game after the
/// daily reset (00:00 UTC) it keeps returning the previous day's counters as they were. So a sync whose counters
/// are exactly the ones stored before the last reset (or already flagged stale) still holds the old day; any
/// change means the game has rolled the day over and the counters are today's.
/// </summary>
/// <param name="Attempts">The previously stored battle attempts.</param>
/// <param name="FromPreviousDay">The stored attempts were synced before the last daily reset, or were already
/// flagged stale.</param>
public sealed record BattleAttemptsBaseline(IReadOnlyList<BattleAttemptRecord> Attempts, bool FromPreviousDay)
{
    public static BattleAttemptsBaseline From(LiveProgressChunk stored, DateTimeOffset storedSyncedAt, DateTimeOffset now) =>
        new(stored.BattleAttempts, stored.BattleAttemptsStale || storedSyncedAt < LastDailyResetAt(now));

    /// <summary>The most recent daily reset at or before <paramref name="now"/>: midnight UTC.</summary>
    public static DateTimeOffset LastDailyResetAt(DateTimeOffset now) => new(now.UtcDateTime.Date, TimeSpan.Zero);

    /// <summary>Whether <paramref name="attempts"/> are the previous day's counters replayed: the stored attempts
    /// predate the reset and every counter is unchanged. No attempts at all is never stale.</summary>
    public bool IsReplayedBy(IReadOnlyCollection<BattleAttemptRecord> attempts) =>
        FromPreviousDay && attempts.Count > 0 && Counters(Attempts).SequenceEqual(Counters(attempts));

    private static IEnumerable<(string CampaignId, string Type, int BattleIndex, int AttemptsLeft, int AttemptsUsed)> Counters(
        IEnumerable<BattleAttemptRecord> attempts) =>
        attempts
            .Select(attempt => (attempt.TacticusCampaignId.Value, attempt.Type, attempt.BattleIndex, attempt.AttemptsLeft, attempt.AttemptsUsed))
            .OrderBy(counter => counter.Value, StringComparer.Ordinal)
            .ThenBy(counter => counter.Type, StringComparer.Ordinal)
            .ThenBy(counter => counter.BattleIndex);
}
