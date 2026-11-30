using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace TacticusPlanner.ServiceDefaults;

/// <summary>
/// Lets <see cref="TelemetryNoiseProcessor"/> tell, when an outgoing HTTP span ends cancelled, whether the standard
/// resilience handler is about to retry it. The handler runs each attempt under its attempt timeout; when that
/// timeout fires, the attempt's span ends cancelled and the retry strategy tries again, unless the request's own
/// token (the total timeout or the caller) was cancelled as well or no retries are left. The attempt timeout's
/// generator runs at the start of each attempt and still sees the request's token there, so it is captured with the
/// attempt number and read back while the attempt's span ends, in the same async flow.
/// </summary>
internal static class ResilienceAttemptScope
{
    private static readonly ResiliencePropertyKey<int> AttemptKey = new("TacticusPlanner.ResilienceAttempt");
    private static readonly AsyncLocal<Attempt?> Current = new();

    /// <summary>
    /// Whether the outgoing call that just ended belongs to an attempt that the retry strategy will follow with
    /// another one, provided it failed from its attempt timeout: the request's token is not cancelled and retries
    /// are left. False outside a resilience attempt.
    /// </summary>
    internal static bool RetryFollowsTimeout =>
        Current.Value is { } attempt && attempt.HasRetriesLeft && !attempt.RequestToken.IsCancellationRequested;

    /// <summary>Installs the capture on a standard handler's attempt timeout, keeping its configured timeout.</summary>
    internal static void Track(HttpStandardResilienceOptions options)
    {
        var attemptTimeout = options.AttemptTimeout;
        var configured = attemptTimeout.TimeoutGenerator;
        attemptTimeout.TimeoutGenerator = arguments =>
        {
            var context = arguments.Context;
            var number = context.Properties.GetValue(AttemptKey, 0) + 1;
            context.Properties.Set(AttemptKey, number);
            // A synchronous write in the timeout strategy's async flow: visible to the attempt it is about to run,
            // and gone once the strategy returns.
            Current.Value = new Attempt(number <= options.Retry.MaxRetryAttempts, context.CancellationToken);
            return configured?.Invoke(arguments) ?? ValueTask.FromResult(attemptTimeout.Timeout);
        };
    }

    private sealed record Attempt(bool HasRetriesLeft, CancellationToken RequestToken);
}
