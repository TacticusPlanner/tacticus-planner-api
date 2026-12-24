using System.IO.Compression;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace TacticusPlanner.ServiceDefaults;

public static class Extensions
{
    private const string LivenessTag = "live";

    // Readiness runs every check (a database round-trip included) and is anonymous, so its result is shared
    // across callers for a few seconds; liveness stays uncached and cheap.
    private static readonly TimeSpan ReadinessCacheDuration = TimeSpan.FromSeconds(5);

    public static IHostApplicationBuilder AddServiceDefaults(
        this IHostApplicationBuilder builder
    )
    {
        builder.ConfigureOpenTelemetry();

        // Brotli is preferred over gzip; HTTPS is safe because responses carry no attacker-reflected secrets.
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = [.. ResponseCompressionDefaults.MimeTypes, "application/problem+json"];
        });

        // The default "Fastest" Brotli level compresses the catalog datasets worse than gzip does (1.1 MB vs 0.66 MB
        // for the whole first visit); Optimal gets it to ~0.35 MB at negligible CPU cost, SmallestSize costs seconds.
        builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Optimal);
        builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Optimal);

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LivenessTag]);
        builder.Services.AddOutputCache();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Retrying a POST/PUT/PATCH/DELETE after a timeout or 5xx can apply it upstream twice; only safe
            // methods (GET, HEAD, OPTIONS, TRACE) are retried.
            http.AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods());
            // No AddServiceDiscovery(): every base URL is absolute, and its handler leaks a resolver (and that
            // resolver's 10 s cleanup timer) each time IHttpClientFactory rotates a handler, so timers, CPU and
            // memory grew with uptime in prod (Microsoft.Extensions.ServiceDiscovery 10.11.1).
        });

        // Every standard handler, including one a client adds in place of the default above, marks its attempts so
        // the telemetry noise processor can drop an attempt that timed out and is retried.
        builder.Services.PostConfigureAll<HttpStandardResilienceOptions>(ResilienceAttemptScope.Track);

        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        // Output caching is opt-in per endpoint; only /health/ready uses it.
        app.UseOutputCache();

        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(LivenessTag),
        }).AllowAnonymous();

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = _ => true,
        }).AllowAnonymous().CacheOutput(new ReadinessCachePolicy());

        return app;
    }

    /// <summary>Caches the readiness response, healthy or not, for <see cref="ReadinessCacheDuration"/> under one
    /// key. Unlike the default output-cache policy it ignores the query string, Host and Authorization headers,
    /// so a caller cannot bypass the cache to force a fresh database round-trip.</summary>
    private sealed class ReadinessCachePolicy : IOutputCachePolicy
    {
        public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            context.EnableOutputCaching = true;
            context.AllowCacheLookup = true;
            context.AllowCacheStorage = true;
            context.AllowLocking = true;
            context.ResponseExpirationTimeSpan = ReadinessCacheDuration;
            context.CacheVaryByRules.VaryByHost = false;
            return ValueTask.CompletedTask;
        }

        public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) =>
            ValueTask.CompletedTask;

        public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation) =>
            ValueTask.CompletedTask;
    }

    /// <summary>Metric streams dropped before export (see <see cref="ConfigureOpenTelemetry"/>). These were the
    /// largest streams in prod's AppMetrics table, and no alert, workbook or audit query reads them. They are kept
    /// when an OTLP endpoint is configured, so the local Aspire dashboard still charts request and dependency
    /// duration.</summary>
    public static readonly IReadOnlyList<string> UnusedMetrics =
    [
        // Outgoing call counts and routing outcomes are in the request and dependency telemetry.
        "http.client.open_connections",
        "http.client.active_requests",
        "aspnetcore.routing.match_attempts",
        // Request rate and latency per route repeat AppRequests. Unsampled counts and latency come from the Container
        // App's ingress (its Requests and ResponseTime platform metrics, and ContainerAppHTTPLogs), and Application
        // Insights' standard metrics (Server requests, Server response time) are aggregated by the exporter on its own
        // meter, which these views don't reach.
        "http.server.request.duration",
        // Concurrency shows in the ingress metrics; nothing reads the in-process gauge.
        "http.server.active_requests",
        // Outgoing call latency repeats AppDependencies and the standard Dependency duration metric.
        "http.client.request.duration",
        // One series per GC generation every export. Memory is covered by dotnet.process.memory.working_set,
        // dotnet.gc.last_collection.memory.committed_size and the Container App's memory metrics.
        "dotnet.gc.last_collection.heap.size",
        "dotnet.gc.last_collection.heap.fragmentation.size",
    ];

    private static void ConfigureOpenTelemetry(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHttpContextAccessor();

        var useOtlpExporter = !string.IsNullOrWhiteSpace(
            builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]
        );

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;

            if (useOtlpExporter)
            {
                logging.AddOtlpExporter();
            }
        });

        var telemetry = builder.Services
            .AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();

                if (useOtlpExporter)
                {
                    // Views apply to every reader of the provider, so with the dashboard attached nothing is dropped,
                    // for Azure Monitor too if both are configured. Deployed environments set no OTLP endpoint.
                    metrics.AddOtlpExporter();
                }
                else
                {
                    foreach (var unused in UnusedMetrics)
                    {
                        metrics.AddView(unused, MetricStreamConfiguration.Drop);
                    }
                }
            })
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        // CORS preflights are about a third of API traffic and would otherwise spend the
                        // trace budget below on requests nobody debugs.
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments("/health")
                            && !HttpMethods.IsOptions(context.Request.Method);
                    })
                    .AddHttpClientInstrumentation()
                    // Registered before UseAzureMonitor below, so it runs before that exporter's processor. It drops
                    // routine leaf spans (fast database calls, most successful Tacticus API calls) once their outcome
                    // is known, on top of the per-trace TracesPerSecond sampling below; see its summary for why.
                    .AddProcessor(services => new TelemetryNoiseProcessor(services.GetService<IHttpContextAccessor>()));

                if (useOtlpExporter)
                {
                    tracing.AddOtlpExporter();
                }
            });

        var applicationInsightsConnectionString =
            builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];

        if (!string.IsNullOrWhiteSpace(applicationInsightsConnectionString))
        {
            telemetry.UseAzureMonitor(options =>
            {
                options.ConnectionString = applicationInsightsConnectionString;
                // The distro's default of 5 traces/s dropped about 40% of prod requests, failures and their
                // logs included, because the decision is made when a request starts. 50 sits above the busiest
                // seconds while still capping ingestion during a traffic spike or bot flood.
                options.TracesPerSecond = 50;
                // Export every log, whatever its trace's sampling decision. The default filter keeps a log only when
                // its trace flags equal Recorded exactly, and System.Diagnostics 11 (OpenTelemetry 1.21) also sets
                // RandomTraceId, so from v2.6.0 nothing logged during a request reached AppTraces or AppExceptions
                // (Azure.Monitor.OpenTelemetry.Exporter 1.8.3). Even with that fixed, a warning or error is worth
                // keeping when its request was sampled out, and the log levels keep the volume low.
                options.EnableTraceBasedLogsSampler = false;
            });
        }
    }
}
