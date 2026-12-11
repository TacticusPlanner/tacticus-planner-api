using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Polly;
using TacticusPlanner.ServiceDefaults;

namespace TacticusPlanner.Api.Tests;

/// <summary>Runs spans through a real tracer pipeline (processor, then an export processor) to check what
/// would reach Azure Monitor and with which status.</summary>
public sealed class TelemetryNoiseProcessorTests
{
    private const string ServerSourceName = "TelemetryNoiseProcessorTests.Server";
    private const string ClientSourceName = "TelemetryNoiseProcessorTests.Client";

    // Wall-clock budgets for the real resilience pipeline. The total leaves room for several attempts even when a
    // busy CI runner delays timers and the first connection's cold start, and the long delay always outlasts it.
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongerThanTotalTimeout = TimeSpan.FromSeconds(10);

    private sealed class CollectingExporter(List<Activity> exported) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                exported.Add(activity);
            }

            return ExportResult.Success;
        }
    }

    private static readonly ActivitySource Server = new(ServerSourceName);
    private static readonly ActivitySource Client = new(ClientSourceName);
    private static readonly ActivitySource Database = new(TelemetryNoiseProcessor.DatabaseSourceName);

    private static List<Activity> Run(Action emit, IHttpContextAccessor? accessor = null)
    {
        var exported = new List<Activity>();
        using (Sdk.CreateTracerProviderBuilder()
            .AddSource(ServerSourceName, ClientSourceName, TelemetryNoiseProcessor.DatabaseSourceName)
            .SetSampler(new AlwaysOnSampler())
            .AddProcessor(new TelemetryNoiseProcessor(accessor))
            .AddProcessor(new SimpleActivityExportProcessor(new CollectingExporter(exported)))
            .Build())
        {
            emit();
        }

        return exported;
    }

    private static void Emit(ActivitySource source, ActivityKind kind, TimeSpan duration, Action<Activity>? configure = null)
    {
        using var activity = source.StartActivity("span", kind)!;
        // Both ends are set so the duration is exactly what was asked for, however long the thread is paused.
        var start = DateTime.UtcNow - duration;
        activity.SetStartTime(start);
        activity.SetEndTime(start + duration);
        configure?.Invoke(activity);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(404)]
    [InlineData(409)]
    [InlineData(422)]
    [InlineData(429)]
    [InlineData(499)]
    public void ExpectedClientErrorsAreExportedAsSuccessfulRequests(int statusCode)
    {
        var exported = Run(() => Emit(Server, ActivityKind.Server, TimeSpan.FromMilliseconds(5),
            activity => activity.SetTag("http.response.status_code", statusCode)));

        Assert.Equal(ActivityStatusCode.Ok, Assert.Single(exported).Status);
    }

    [Theory]
    [InlineData(200, ActivityStatusCode.Unset)]
    [InlineData(403, ActivityStatusCode.Unset)]
    [InlineData(500, ActivityStatusCode.Error)]
    public void OtherRequestOutcomesAreLeftAsTheyAre(int statusCode, ActivityStatusCode status)
    {
        var exported = Run(() => Emit(Server, ActivityKind.Server, TimeSpan.FromMilliseconds(5), activity =>
        {
            activity.SetTag("http.response.status_code", statusCode);
            activity.SetStatus(status);
        }));

        Assert.Equal(status, Assert.Single(exported).Status);
    }

    [Fact]
    public void FastSuccessfulDatabaseSpansAreDroppedAndSlowOrFailedOnesKept()
    {
        var exported = Run(() =>
        {
            Emit(Database, ActivityKind.Client, TimeSpan.FromMilliseconds(5));
            Emit(Database, ActivityKind.Client, TimeSpan.FromMilliseconds(250), activity => activity.DisplayName = "slow");
            Emit(Database, ActivityKind.Client, TimeSpan.FromMilliseconds(5), activity =>
            {
                activity.DisplayName = "failed";
                activity.SetStatus(ActivityStatusCode.Error);
            });
        });

        Assert.Equal(["slow", "failed"], exported.Select(activity => activity.DisplayName));
    }

    [Fact]
    public void FastOutgoingHttpSpansAreKept()
    {
        var exported = Run(() => Emit(Client, ActivityKind.Client, TimeSpan.FromMilliseconds(5)));

        Assert.Single(exported);
    }

    [Fact]
    public void CancelledOutgoingSpansAreDroppedOnlyWhenTheCallerClosedTheRequest()
    {
        using var aborted = new CancellationTokenSource();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = aborted.Token } };
        void EmitCancelled() => Emit(Client, ActivityKind.Client, TimeSpan.FromSeconds(10), activity =>
        {
            activity.SetTag("error.type", typeof(TaskCanceledException).FullName);
            activity.SetStatus(ActivityStatusCode.Error);
        });

        Assert.Single(Run(EmitCancelled, accessor));

        aborted.Cancel();
        Assert.Empty(Run(EmitCancelled, accessor));
    }

    [Fact]
    public void OtherFailuresAreKeptWhenTheCallerClosedTheRequest()
    {
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = aborted.Token } };

        var exported = Run(() =>
        {
            Emit(Database, ActivityKind.Client, TimeSpan.FromMilliseconds(5), activity =>
            {
                activity.DisplayName = "failed";
                activity.AddException(new InvalidOperationException("23505"));
                activity.SetStatus(ActivityStatusCode.Error);
            });
            Emit(Database, ActivityKind.Client, TimeSpan.FromMilliseconds(5), activity =>
            {
                activity.DisplayName = "cancelled";
                activity.AddException(new OperationCanceledException());
                activity.SetStatus(ActivityStatusCode.Error);
            });
        }, accessor);

        Assert.Equal("failed", Assert.Single(exported).DisplayName);
    }

    [Fact]
    public async Task AttemptsThatTimedOutAndWereRetriedAreDroppedAndTheLastOneIsKept()
    {
        using var upstream = new Upstream(respondFrom: int.MaxValue);
        var (exported, host) = BuildHost();
        using (host)
        {
            var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

            await Assert.ThrowsAsync<Polly.Timeout.TimeoutRejectedException>(
                () => client.GetAsync(upstream.Uri, TestContext.Current.CancellationToken));
        }

        // Several attempts timed out and were retried; only the last one is reported.
        Assert.True(await upstream.ConnectionsAsync(atLeast: 2) > 1);
        var span = Assert.Single(exported, activity => activity.Kind == ActivityKind.Client);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
    }

    [Fact]
    public async Task AnAttemptThatTimedOutBeforeARetrySucceededIsDropped()
    {
        using var upstream = new Upstream(respondFrom: 2);
        var (exported, host) = BuildHost();
        using (host)
        {
            var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

            using var response = await client.GetAsync(upstream.Uri, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var span = Assert.Single(exported, activity => activity.Kind == ActivityKind.Client);
        Assert.NotEqual(ActivityStatusCode.Error, span.Status);
    }

    [Fact]
    public async Task ATimedOutAttemptThatIsNotRetriedIsKept()
    {
        using var upstream = new Upstream(respondFrom: int.MaxValue);
        var (exported, host) = BuildHost();
        using (host)
        {
            var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

            // ServiceDefaults never retries an unsafe method, so its attempt timeout is the final outcome.
            using var content = new StringContent("{}");
            await Assert.ThrowsAsync<Polly.Timeout.TimeoutRejectedException>(
                () => client.PostAsync(upstream.Uri, content, TestContext.Current.CancellationToken));
        }

        Assert.Equal(1, await upstream.ConnectionsAsync(atLeast: 1));
        Assert.Equal(ActivityStatusCode.Error, Assert.Single(exported, activity => activity.Kind == ActivityKind.Client).Status);
    }

    [Fact]
    public async Task ATimedOutAttemptIsKeptWhenTheTotalTimeoutEndsBeforeTheRetryDelay()
    {
        using var upstream = new Upstream(respondFrom: int.MaxValue);
        var (exported, host) = BuildHost(retryDelay: LongerThanTotalTimeout);
        using (host)
        {
            var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

            await Assert.ThrowsAsync<Polly.Timeout.TimeoutRejectedException>(
                () => client.GetAsync(upstream.Uri, TestContext.Current.CancellationToken));
        }

        // The first attempt timed out with less of the total timeout left than the delay before the retry, so it ended
        // the request during that delay: no second attempt ran, and the first one is the request's only record.
        Assert.Equal(1, await upstream.ConnectionsAsync(atLeast: 1));
        Assert.Equal(ActivityStatusCode.Error, Assert.Single(exported, activity => activity.Kind == ActivityKind.Client).Status);
    }

    [Fact]
    public async Task ATimedOutAttemptIsKeptWhenACustomDelayGeneratorChoosesTheRetryDelay()
    {
        using var upstream = new Upstream(respondFrom: int.MaxValue);
        // The configured backoff is zero, but a client's own generator waits past the total timeout:
        // its delay can't be bounded, so the timed-out attempt must not be dropped.
        var (exported, host) = BuildHost(configure: retry =>
            retry.DelayGenerator = _ => ValueTask.FromResult<TimeSpan?>(LongerThanTotalTimeout));
        using (host)
        {
            var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

            await Assert.ThrowsAsync<Polly.Timeout.TimeoutRejectedException>(
                () => client.GetAsync(upstream.Uri, TestContext.Current.CancellationToken));
        }

        Assert.Equal(1, await upstream.ConnectionsAsync(atLeast: 1));
        Assert.Equal(ActivityStatusCode.Error, Assert.Single(exported, activity => activity.Kind == ActivityKind.Client).Status);
    }

    [Fact]
    public async Task ATimedOutAttemptIsKeptWhenARetryCallbackCanOutlastTheTotalTimeout()
    {
        using var upstream = new Upstream(respondFrom: int.MaxValue);
        // No backoff, but a client's own OnRetry waits past the total timeout on the request's token, so it ends the
        // request inside the callback before a second attempt starts.
        var (exported, host) = BuildHost(configure: retry =>
            retry.OnRetry = arguments => new ValueTask(Task.Delay(LongerThanTotalTimeout, arguments.Context.CancellationToken)));
        using (host)
        {
            var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

            await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(upstream.Uri, TestContext.Current.CancellationToken));
        }

        Assert.Equal(1, await upstream.ConnectionsAsync(atLeast: 1));
        Assert.Equal(ActivityStatusCode.Error, Assert.Single(exported, activity => activity.Kind == ActivityKind.Client).Status);
    }

    [Fact]
    public async Task TheDeadlineComesFromTheTotalTimeoutsOwnGenerator()
    {
        using var upstream = new Upstream(respondFrom: int.MaxValue);
        // The total timeout comes from a generator instead of its 30 s default: the deadline must follow
        // what the generator returned when the timer started, so retried attempts are still dropped.
        var (exported, host) = BuildHost(totalTimeoutGenerator: TotalTimeout);
        using (host)
        {
            var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

            await Assert.ThrowsAsync<Polly.Timeout.TimeoutRejectedException>(
                () => client.GetAsync(upstream.Uri, TestContext.Current.CancellationToken));
        }

        Assert.True(await upstream.ConnectionsAsync(atLeast: 2) > 1);
        Assert.Equal(ActivityStatusCode.Error, Assert.Single(exported, activity => activity.Kind == ActivityKind.Client).Status);
    }

    /// <summary>The real ServiceDefaults pipeline (resilience handler, HttpClient tracing, this processor) with short
    /// timeouts: <see cref="AttemptTimeout"/> per attempt, <see cref="TotalTimeout"/> in total, and a constant <paramref name="retryDelay"/> (none by default)
    /// between attempts; <paramref name="configure"/> adjusts the retry options further.</summary>
    private static (List<Activity> Exported, IHost Host) BuildHost(
        TimeSpan retryDelay = default, Action<HttpRetryStrategyOptions>? configure = null, TimeSpan? totalTimeoutGenerator = null)
    {
        var exported = new List<Activity>();
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        // The tracer provider owns (and disposes) the processor it creates.
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing
            .AddProcessor(_ => new SimpleActivityExportProcessor(new CollectingExporter(exported))));
        builder.Services.AddHttpClient("upstream");
        if (totalTimeoutGenerator is { } generated)
        {
            // Configured before ServiceDefaults' post-configuration, the way a client's own handler options are.
            builder.Services.ConfigureAll<HttpStandardResilienceOptions>(options =>
                options.TotalRequestTimeout.TimeoutGenerator = _ => ValueTask.FromResult(generated));
        }

        builder.Services.PostConfigureAll<HttpStandardResilienceOptions>(options =>
        {
            options.AttemptTimeout.Timeout = AttemptTimeout;
            options.TotalRequestTimeout.Timeout = totalTimeoutGenerator is null ? TotalTimeout : TimeSpan.FromSeconds(30);
            options.Retry.Delay = retryDelay;
            options.Retry.BackoffType = DelayBackoffType.Constant;
            options.Retry.UseJitter = false;
            configure?.Invoke(options.Retry);
        });
        var host = builder.Build();
        host.Services.GetRequiredService<TracerProvider>();
        return (exported, host);
    }

    /// <summary>A loopback HTTP server that never answers its first connections and answers 200 from connection
    /// number <c>respondFrom</c> on.</summary>
    private sealed class Upstream : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly List<TcpClient> clients = [];
        private int connections;

        public Upstream(int respondFrom)
        {
            listener.Start();
            Uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/resource");
            _ = AcceptAsync(respondFrom);
        }

        public Uri Uri { get; }

        /// <summary>The connections accepted so far, once at least <paramref name="atLeast"/> are (or after 5 s).
        /// A client's connect completes before the accept loop counts it, and a busy thread pool can delay that
        /// loop past the end of the request.</summary>
        public async Task<int> ConnectionsAsync(int atLeast)
        {
            var deadline = Stopwatch.GetTimestamp() + (5 * Stopwatch.Frequency);
            while (Volatile.Read(ref connections) < atLeast && Stopwatch.GetTimestamp() < deadline)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            return Volatile.Read(ref connections);
        }

        public void Dispose()
        {
            stop.Cancel();
            listener.Stop();
            lock (clients)
            {
                clients.ForEach(client => client.Dispose());
            }

            stop.Dispose();
        }

        private async Task AcceptAsync(int respondFrom)
        {
            try
            {
                while (true)
                {
                    var client = await listener.AcceptTcpClientAsync(stop.Token);
                    lock (clients)
                    {
                        clients.Add(client);
                    }

                    if (Interlocked.Increment(ref connections) >= respondFrom)
                    {
                        _ = RespondAsync(client);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Dispose stopped the listener; nothing more to accept.
            }
        }

        private async Task RespondAsync(TcpClient client)
        {
            var stream = client.GetStream();
            // The request headers end with a blank line; the body (if any) is not read.
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(stop.Token)))
            {
                // Skip each header line.
            }

            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), stop.Token);
        }
    }
}
