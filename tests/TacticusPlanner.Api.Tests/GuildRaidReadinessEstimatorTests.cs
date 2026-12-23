using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.PlayerData.Chunks;

namespace TacticusPlanner.Api.Tests;

/// <summary>What a synced bucket holds later on (spec: guild-raid-readiness).</summary>
public sealed class GuildRaidReadinessEstimatorTests
{
    private const int TwelveHours = 43_200;

    private static readonly DateTimeOffset Midnight = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void HitsAloneCloseInOnTheCount()
    {
        // Known since 0:00, asked at `asOf`, both in hours; "least, most, next".
        static (int, int, double?) At(double asOf, params double[] hits)
        {
            var bucket = GuildRaidReadinessEstimator.EstimateFromHits(
                Midnight, hits.Select(hour => Midnight.AddHours(hour)), Midnight.AddHours(asOf), 3, TimeSpan.FromHours(12));
            return (bucket.Current, bucket.AtMost, bucket.NextAt is { } next ? (next - Midnight).TotalHours : null);
        }

        Assert.Equal((0, 3, null), At(0));
        Assert.Equal((1, 3, null), At(12));
        // Nobody stays below the maximum for 36 hours without a hit.
        Assert.Equal((3, 3, null), At(36));
        Assert.Equal((2, 2, 52d), At(41, 40));
        // Three hits at once show there were three.
        Assert.Equal((0, 0, 13d), At(2, 1, 1, 1));
        // The two ends agree on the count but not on the minute, so the later arrival holds.
        Assert.Equal((2, 2, 48d), At(37, 30));
    }

    [Fact]
    public void TimeAtTheMaximumBurnsTokens()
    {
        // Counted from `from` to `until`, in hours; hits known since 0:00.
        static (double, double) Burned(double from, double until, params double[] hits)
        {
            var burned = GuildRaidReadinessEstimator.BurnedFromHits(
                Midnight, hits.Select(hour => Midnight.AddHours(hour)), Midnight.AddHours(from), Midnight.AddHours(until), 3,
                TimeSpan.FromHours(12));
            return (Math.Round(burned.Least, 6), Math.Round(burned.Most, 6));
        }

        // Full from the start, or only after 36 hours.
        Assert.Equal((1, 4), Burned(0, 48));
        // Both are full by the time counting starts.
        Assert.Equal((2, 2), Burned(48, 72));
        // The hit at 60 stops it for 12 hours; one that follows within them, for 12 more.
        Assert.Equal((1, 1), Burned(48, 72, 60));
        Assert.Equal((1.5, 1.5), Burned(48, 90, 60, 66));
        // More hits than tokens never push it below zero: full again 36 hours after the last.
        Assert.Equal((0, 0), Burned(48, 84, 48, 48, 48, 48));
        Assert.Equal((1, 1), Burned(48, 96, 48, 48, 48, 48));
    }

    [Theory]
    [InlineData(9.99, 1, 10)]
    [InlineData(10, 2, 22)]
    [InlineData(13, 1, 22)]
    [InlineData(23, 2, 34)]
    [InlineData(34, 3, null)]
    [InlineData(200, 3, null)]
    public void WorkedExample(double asOf, int current, int? nextAt) =>
        Assert.Equal(Expected(current, nextAt), Estimate(Bucket(1, nextIn: 7_200), asOf, 13));

    [Theory]
    [InlineData(20, 2, 21)]
    [InlineData(23, 3, null)]
    public void AHitFromAFullBucketStartsRegeneration(double asOf, int current, int? nextAt) =>
        Assert.Equal(Expected(current, nextAt), Estimate(Bucket(3), asOf, 9));

    [Fact]
    public void HitsBeforeTheSyncAreAlreadyCounted()
    {
        Assert.Equal(Expected(3, null), Estimate(Bucket(3), 9, 5, 7.5));
        // A hit at the instant of the sync did not start after it.
        Assert.Equal(Expected(3, null), Estimate(Bucket(3), 9, 8));
    }

    [Fact]
    public void AnArrivalAtTheInstantOfAHitCountsFirst()
    {
        // 2 of 3, full at 10:00, and spent then: regeneration starts over from the hit.
        Assert.Equal(Expected(2, 22), Estimate(Bucket(2, nextIn: 7_200), 11, 10));
        Assert.Equal(Expected(0, 22), Estimate(Bucket(0, nextIn: 7_200), 11, 10));
    }

    [Fact]
    public void AHitAtZeroStaysAtZeroAndKeepsTheTimer() =>
        Assert.Equal(Expected(0, 10), Estimate(Bucket(0, nextIn: 7_200), 9.5, 9));

    [Fact]
    public void HitsAreReplayedInStartOrder() =>
        Assert.Equal(Estimate(Bucket(3), 40, 9, 10, 11, 30), Estimate(Bucket(3), 40, 30, 11, 9, 10));

    [Fact]
    public void MoreThanTheMaximumStartsRegenerationOnlyBelowIt()
    {
        Assert.Equal(Expected(3, null), Estimate(Bucket(4), 12, 9));
        Assert.Equal(Expected(2, 22), Estimate(Bucket(4), 12, 9, 10));
    }

    [Fact]
    public void ABucketWithoutARegenerationTimeIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(
            () => GuildRaidReadinessEstimator.Estimate(new TokenBucketRecord { Max = 3 }, At(8), [], At(9)));

    // Synced at 08:00; every time is in hours of that day.
    private static GuildRaidReadinessBucket Estimate(TokenBucketRecord bucket, double asOf, params double[] hits) =>
        GuildRaidReadinessEstimator.Estimate(bucket, At(8), hits.Select(At), At(asOf));

    private static GuildRaidReadinessBucket Expected(int current, int? nextAt) =>
        new(current, current, 3, nextAt is { } hour ? At(hour) : null, TwelveHours);

    private static TokenBucketRecord Bucket(int current, int nextIn = 0) =>
        new() { Current = current, Max = 3, NextTokenInSeconds = nextIn, RegenDelayInSeconds = TwelveHours };

    private static DateTimeOffset At(double hour) => Midnight.AddHours(hour);
}
