using System.Buffers.Binary;
using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using OpenTelemetry;

namespace TacticusPlanner.ServiceDefaults;

/// <summary>
/// Trims spans before they are exported, so the telemetry shows what needs attention and ingestion stays cheap.
/// It must run before the exporter's processor: an exporter skips a span whose <see cref="Activity.Recorded"/>
/// flag is cleared, and Azure Monitor reads <see cref="Activity.Status"/> to decide whether a request failed.
/// <list type="bullet">
/// <item>Expected client errors (<see cref="ExpectedClientErrors"/>) on a request are marked <see cref="ActivityStatusCode.Ok"/>,
/// so they are not reported as failed requests. The status code is still exported.</item>
/// <item>Database spans that succeeded faster than <see cref="SlowDatabaseSpan"/> are dropped. Failed and slow ones are kept.</item>
/// <item>An outgoing span that failed by cancellation is dropped when the caller had already closed the request, since
/// the cancellation is the caller's doing. The request itself is still exported (as a 499).</item>
/// <item>An outgoing span that failed by cancellation is dropped when its resilience attempt timed out and the attempt
/// will be retried (see <see cref="ResilienceAttemptScope"/>): a retry that recovers left nothing to report, and one
/// that doesn't ends in a total timeout whose last attempt is kept.</item>
/// <item>Successful calls to the Tacticus API (<see cref="TacticusApiHost"/>) are kept for one trace in
/// <see cref="KeepOneSuccessfulTacticusCallIn"/>. Failed ones (an error status, a non-2xx response, an exception),
/// slow ones (<see cref="SlowTacticusApiCall"/>) and retries (<see cref="ResilienceAttemptScope.IsRetry"/>) are always
/// kept, so a failed attempt that a retry recovered shows next to that retry instead of looking unrecovered.</item>
/// </list>
/// <para>
/// Dropping happens here, when a span ends, rather than in a sampler: a sampler decides when a span starts, before
/// its outcome is known, so it can't keep failures. Clearing <see cref="ActivityTraceFlags.Recorded"/> on a leaf span
/// keeps traces consistent: the outgoing HTTP and database spans dropped here have no children in this process, and
/// their parent request was already admitted by the distro's rate-limited sampler (<c>TracesPerSecond</c>), which
/// still decides per trace. Processors registered after this one see a dropped span too, so Application Insights'
/// standard metrics (dependency calls and duration) still count the calls dropped here.
/// </para>
/// </summary>
public sealed class TelemetryNoiseProcessor(IHttpContextAccessor? httpContextAccessor) : BaseProcessor<Activity>
{
    /// <summary>The <c>ActivitySource</c> Npgsql traces commands and connection opens with.</summary>
    public const string DatabaseSourceName = "Npgsql";

    /// <summary>Database spans at least this long are kept; prod's p95 is under 10 ms.</summary>
    public static readonly TimeSpan SlowDatabaseSpan = TimeSpan.FromMilliseconds(100);

    /// <summary>Responses that are the designed outcome for a bad or stale client request, not a server failure:
    /// validation (400), auth (401), missing data (404), conflicts (409), a Tacticus API key the game refused (422),
    /// the rate limiter (429) and requests the client abandoned (499).</summary>
    public static readonly IReadOnlySet<int> ExpectedClientErrors = new HashSet<int> { 400, 401, 404, 409, 422, 429, 499 };

    /// <summary>The upstream game API: the largest source of dependency rows in prod (about 5,000 calls a day).</summary>
    public const string TacticusApiHost = "api.tacticusgame.com";

    /// <summary>Successful Tacticus API calls are kept for one trace in this many, chosen by trace id, so a kept trace
    /// shows all its calls and the kept calls still give a latency baseline.</summary>
    public const int KeepOneSuccessfulTacticusCallIn = 10;

    /// <summary>Tacticus API calls at least this long are kept; prod's p95 is about 1.4 s and p99 about 3 s.</summary>
    public static readonly TimeSpan SlowTacticusApiCall = TimeSpan.FromSeconds(3);

    public override void OnEnd(Activity data)
    {
        if (data.Kind == ActivityKind.Server)
        {
            if (data.Status == ActivityStatusCode.Unset
                && StatusCode(data) is { } statusCode
                && ExpectedClientErrors.Contains(statusCode))
            {
                data.SetStatus(ActivityStatusCode.Ok);
            }

            return;
        }

        if (data.Status == ActivityStatusCode.Error)
        {
            if (FailedFromCancellation(data)
                && (httpContextAccessor?.HttpContext?.RequestAborted.IsCancellationRequested == true
                    || WillBeRetried(data)))
            {
                Drop(data);
            }

            return;
        }

        if (data.Source.Name == DatabaseSourceName && data.Duration < SlowDatabaseSpan)
        {
            Drop(data);
            return;
        }

        if (IsRoutineTacticusApiCall(data) && !ResilienceAttemptScope.IsRetry && !KeepsSuccessfulTacticusCalls(data.TraceId))
        {
            Drop(data);
        }
    }

    /// <summary>An outgoing call to <see cref="TacticusApiHost"/> that answered 2xx faster than
    /// <see cref="SlowTacticusApiCall"/> with no error recorded. The caller has already ruled out an error status.</summary>
    private static bool IsRoutineTacticusApiCall(Activity activity) =>
        activity.Kind == ActivityKind.Client
        && activity.GetTagItem("server.address") is string host
        && string.Equals(host, TacticusApiHost, StringComparison.OrdinalIgnoreCase)
        && StatusCode(activity) is >= 200 and < 300
        && activity.GetTagItem("error.type") is null
        && !activity.Events.Any(spanEvent => spanEvent.Name == "exception")
        && activity.Duration < SlowTacticusApiCall;

    /// <summary>Whether the trace is one whose successful Tacticus API calls are kept. Decided from the random low
    /// bytes of the trace id, so every call in the trace gets the same answer.</summary>
    public static bool KeepsSuccessfulTacticusCalls(ActivityTraceId traceId)
    {
        Span<byte> bytes = stackalloc byte[16];
        traceId.CopyTo(bytes);
        return BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]) % KeepOneSuccessfulTacticusCallIn == 0;
    }

    /// <summary>Whether the span failed because it was cancelled, per its <c>error.type</c> tag or a recorded
    /// exception. Any other failure is kept even when the request was aborted.</summary>
    private static bool FailedFromCancellation(Activity activity) =>
        IsCancellation(activity.GetTagItem("error.type") as string)
        || activity.Events.Any(spanEvent => spanEvent.Name == "exception"
            && IsCancellation(spanEvent.Tags.FirstOrDefault(tag => tag.Key == "exception.type").Value as string));

    /// <summary>A cancelled attempt whose request still has budget and retries left was cut by its attempt timeout,
    /// and the retry strategy repeats it when the method is safe (ServiceDefaults disables retries for the others).</summary>
    private static bool WillBeRetried(Activity activity) =>
        ResilienceAttemptScope.RetryFollowsTimeout
        && activity.GetTagItem("http.request.method") is string method
        && (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method));

    private static bool IsCancellation(string? type) =>
        type is not null && type.Contains("Cancel", StringComparison.OrdinalIgnoreCase);

    private static int? StatusCode(Activity activity) => activity.GetTagItem("http.response.status_code") switch
    {
        int value => value,
        string text when int.TryParse(text, out var parsed) => parsed,
        _ => null,
    };

    private static void Drop(Activity activity) => activity.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
}
