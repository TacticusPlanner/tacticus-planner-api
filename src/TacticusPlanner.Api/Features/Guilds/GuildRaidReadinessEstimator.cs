using TacticusPlanner.Domain.PlayerData.Chunks;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>A player's estimated raid tokens or bombs.</summary>
/// <param name="Current">How many there are, or at least are.</param>
/// <param name="AtMost">How many there are at most; above <paramref name="Current"/> while the player's hits don't tell
/// yet.</param>
/// <param name="NextAt">When the next one arrives; null when full or while the count is a range.</param>
/// <param name="RegenSeconds">How long one takes to regenerate.</param>
public sealed record GuildRaidReadinessBucket(
    int Current, int AtMost, int Max, DateTimeOffset? NextAt, int RegenSeconds);

/// <summary>Tokens that never came because the player was at the maximum: one per regeneration time spent there.</summary>
/// <param name="Least">At least this many, in fractions of a token.</param>
/// <param name="Most">At most this many; above <paramref name="Least"/> while the player's hits don't tell yet.</param>
public sealed record GuildRaidBurnedTokens(double Least, double Most);

/// <summary>Works out what a synced bucket holds later on (spec: guild-raid-readiness, "Tokens and bombs are estimated
/// from the last sync and the stored hits").</summary>
public static class GuildRaidReadinessEstimator
{
    /// <summary>
    /// Replays <paramref name="spends"/> (when hits started, in any order; those not after
    /// <paramref name="syncedAt"/> are already in the synced figures, and those after <paramref name="asOf"/> are ignored) and the regeneration up to
    /// <paramref name="asOf"/>.
    /// </summary>
    /// <param name="bucket">Must have a positive regeneration time.</param>
    public static GuildRaidReadinessBucket Estimate(
        TokenBucketRecord bucket, DateTimeOffset syncedAt, IEnumerable<DateTimeOffset> spends, DateTimeOffset asOf)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bucket.RegenDelayInSeconds);

        var regen = TimeSpan.FromSeconds(bucket.RegenDelayInSeconds);
        var current = bucket.Current;
        DateTimeOffset? nextAt = current < bucket.Max ? syncedAt.AddSeconds(bucket.NextTokenInSeconds) : null;

        void RegenerateUntil(DateTimeOffset until)
        {
            while (nextAt is { } arrival && arrival <= until)
            {
                current++;
                nextAt = current < bucket.Max ? arrival + regen : null;
            }
        }

        foreach (var spentAt in spends.Where(spend => spend > syncedAt && spend <= asOf).Order())
        {
            RegenerateUntil(spentAt);
            current = Math.Max(0, current - 1);
            if (nextAt is null && current < bucket.Max)
            {
                nextAt = spentAt + regen;
            }
        }

        RegenerateUntil(asOf);
        return new GuildRaidReadinessBucket(current, current, bucket.Max, nextAt, bucket.RegenDelayInSeconds);
    }

    /// <summary>
    /// Replays <paramref name="spends"/> from <paramref name="since"/> twice, from an empty and from a full bucket. The two
    /// close in on each other whenever the full one stops regenerating at <paramref name="max"/> or a hit shows that the
    /// empty one held at least 1, and the truth is always between them.
    /// </summary>
    public static GuildRaidReadinessBucket EstimateFromHits(
        DateTimeOffset since, IEnumerable<DateTimeOffset> spends, DateTimeOffset asOf, int max, TimeSpan regeneration)
    {
        // In ticks of regeneration: one unit is worth `one`.
        var one = regeneration.Ticks;
        var (least, most) = (0L, max * one);
        var at = since;

        void RegenerateUntil(DateTimeOffset until)
        {
            var elapsed = Math.Max(0, (until - at).Ticks);
            least = Math.Min(max * one, least + elapsed);
            most = Math.Min(max * one, most + elapsed);
            at = until;
        }

        foreach (var spentAt in spends.Where(spend => spend >= since && spend <= asOf).Order())
        {
            RegenerateUntil(spentAt);
            least = Math.Max(0, least - one);
            most = Math.Max(0, most - one);
        }

        RegenerateUntil(asOf);
        var (current, atMost) = ((int)(least / one), (int)(most / one));
        // The later of the two arrivals: by then it is certain.
        DateTimeOffset? nextAt = current == atMost && current < max ? asOf.AddTicks(one - (least % one)) : null;
        return new GuildRaidReadinessBucket(current, atMost, max, nextAt, (int)regeneration.TotalSeconds);
    }

    /// <summary>
    /// What a player burned between <paramref name="from"/> and <paramref name="until"/>, by the same two replays as
    /// <see cref="EstimateFromHits"/>: starting empty reaches the maximum last and burns the least, starting full the most.
    /// </summary>
    public static GuildRaidBurnedTokens BurnedFromHits(
        DateTimeOffset since, IEnumerable<DateTimeOffset> spends, DateTimeOffset from, DateTimeOffset until, int max,
        TimeSpan regeneration)
    {
        var hits = spends.Where(spend => spend >= since && spend <= until).Order().ToList();

        double Burned(TimeSpan missing)
        {
            var burned = TimeSpan.Zero;
            // Without another hit, the bucket is full from here on.
            var fullAt = since + missing;

            void BurnUntil(DateTimeOffset end)
            {
                var start = fullAt > from ? fullAt : from;
                if (end > start)
                {
                    burned += end - start;
                }
            }

            foreach (var spentAt in hits)
            {
                BurnUntil(spentAt);
                var next = (fullAt > spentAt ? fullAt : spentAt) + regeneration;
                // Never below zero.
                var empty = spentAt + (regeneration * max);
                fullAt = next < empty ? next : empty;
            }

            BurnUntil(until);
            return burned / regeneration;
        }

        return new GuildRaidBurnedTokens(Burned(regeneration * max), Burned(TimeSpan.Zero));
    }
}
