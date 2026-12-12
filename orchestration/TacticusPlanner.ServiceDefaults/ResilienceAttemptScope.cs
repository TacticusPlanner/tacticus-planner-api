using System.Diagnostics;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace TacticusPlanner.ServiceDefaults;

/// <summary>
/// Lets <see cref="TelemetryNoiseProcessor"/> tell, when an outgoing HTTP span ends cancelled, whether the standard
/// resilience handler is about to retry it. The handler runs each attempt under its attempt timeout; when that
/// timeout fires, the attempt's span ends cancelled and the retry strategy tries again, unless the request's own
/// token (the total timeout or the caller) was cancelled as well, no retries are left, or the total timeout runs out
/// during the delay before the next attempt. The total timeout's generator records the request's deadline as its timer
/// starts. The attempt timeout's generator runs at the start of each attempt and still sees the request's token there,
/// so it is captured with the attempt number and that deadline and read back while the attempt's span ends, in the
/// same async flow. The attempt number also tells it whether a call is a retry.
/// </summary>
internal static class ResilienceAttemptScope
{
    private static readonly ResiliencePropertyKey<int> AttemptKey = new("TacticusPlanner.ResilienceAttempt");
    private static readonly ResiliencePropertyKey<long> DeadlineKey = new("TacticusPlanner.ResilienceDeadline");
    private static readonly AsyncLocal<Attempt?> Current = new();

    /// <summary>The generator <see cref="HttpRetryStrategyOptions.ShouldRetryAfterHeader"/> installs: a cached
    /// delegate, so equality recognizes it and tells it apart from a generator a client set itself.</summary>
    private static readonly Func<Polly.Retry.RetryDelayGeneratorArguments<HttpResponseMessage>, ValueTask<TimeSpan?>>? RetryAfterGenerator =
        new HttpRetryStrategyOptions { ShouldRetryAfterHeader = true }.DelayGenerator;

    /// <summary>
    /// Whether the outgoing call that just ended belongs to an attempt that the retry strategy will follow with
    /// another one, provided it failed from its attempt timeout: the request's token is not cancelled, retries are
    /// left, and the longest delay the strategy could wait before the next attempt still ends before the total
    /// timeout. False outside a resilience attempt, and whenever that delay or the deadline can't be bounded.
    /// </summary>
    internal static bool RetryFollowsTimeout =>
        Current.Value is { } attempt
        && attempt.HasRetriesLeft
        && !attempt.RequestToken.IsCancellationRequested
        && attempt.NextDelayBound is { } nextDelay
        && attempt.Deadline is { } deadline
        && Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline) > nextDelay;

    /// <summary>
    /// Whether the outgoing call that just ended is a retry: an earlier attempt of the same request failed or timed
    /// out. False outside a resilience attempt.
    /// </summary>
    internal static bool IsRetry => Current.Value is { Number: > 1 };

    /// <summary>
    /// Installs the capture on a standard handler's timeouts, keeping their configured values: the total timeout
    /// records the request's deadline as its timer starts, and the attempt timeout records each attempt.
    /// </summary>
    internal static void Track(HttpStandardResilienceOptions options)
    {
        var totalTimeout = options.TotalRequestTimeout;
        var configuredTotal = totalTimeout.TimeoutGenerator;
        totalTimeout.TimeoutGenerator = async arguments =>
        {
            var timeout = configuredTotal is null ? totalTimeout.Timeout : await configuredTotal(arguments);
            // Polly starts the timer right after this returns, so the deadline is at worst a moment early, which only
            // keeps a span that could have been dropped.
            if (timeout > TimeSpan.Zero && timeout != System.Threading.Timeout.InfiniteTimeSpan)
            {
                arguments.Context.Properties.Set(DeadlineKey,
                    Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency));
            }

            return timeout;
        };

        var attemptTimeout = options.AttemptTimeout;
        var configured = attemptTimeout.TimeoutGenerator;
        attemptTimeout.TimeoutGenerator = arguments =>
        {
            var context = arguments.Context;
            var number = context.Properties.GetValue(AttemptKey, 0) + 1;
            context.Properties.Set(AttemptKey, number);

            // A synchronous write in the timeout strategy's async flow: visible to the attempt it is about to run,
            // and gone once the strategy returns.
            var hasRetriesLeft = number <= options.Retry.MaxRetryAttempts;
            Current.Value = new Attempt(
                number,
                hasRetriesLeft,
                context.Properties.TryGetValue(DeadlineKey, out var deadline) ? deadline : null,
                // Polly awaits these callbacks between a timed-out attempt and the next one; a client's own can take
                // any time, so the wait can't be bounded with them in place.
                hasRetriesLeft && options.Retry.OnRetry is null && options.AttemptTimeout.OnTimeout is null
                    ? NextDelayBound(options.Retry, number)
                    : null,
                context.CancellationToken);
            return configured?.Invoke(arguments) ?? ValueTask.FromResult(attemptTimeout.Timeout);
        };
    }

    /// <summary>
    /// The longest delay the retry strategy can wait after attempt <paramref name="attempt"/> (1-based) timed out, or
    /// null when it can't be bounded. A timed-out attempt has no response, so a <c>Retry-After</c> header can't set
    /// that delay and the backoff applies; any other delay generator is unknown. Polly's jittered exponential
    /// backoff stays under <c>Delay × 2^attempt / 1.4</c>; the bounds below leave margin on top.
    /// </summary>
    private static TimeSpan? NextDelayBound(HttpRetryStrategyOptions retry, int attempt)
    {
        if (retry.DelayGenerator is { } generator && !Equals(generator, RetryAfterGenerator))
            return null;

        var factor = retry.BackoffType switch
        {
            DelayBackoffType.Constant => retry.UseJitter ? 1.5 : 1,
            DelayBackoffType.Linear => attempt * (retry.UseJitter ? 1.5 : 1),
            _ => Math.Pow(2, retry.UseJitter ? attempt : attempt - 1),
        };
        var ticks = retry.Delay.Ticks * factor;
        var bound = ticks >= TimeSpan.MaxValue.Ticks ? TimeSpan.MaxValue : TimeSpan.FromTicks((long)ticks);
        return retry.MaxDelay is { } max && max < bound ? max : bound;
    }

    private sealed record Attempt(int Number, bool HasRetriesLeft, long? Deadline, TimeSpan? NextDelayBound, CancellationToken RequestToken);
}
