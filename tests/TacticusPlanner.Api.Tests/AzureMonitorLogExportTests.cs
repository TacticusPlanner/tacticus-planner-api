using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using TacticusPlanner.ServiceDefaults;

namespace TacticusPlanner.Api.Tests;

/// <summary>Sends logs through the real Azure Monitor exporter to a local ingestion endpoint, to check that what the
/// API logs while it serves a request reaches Application Insights.</summary>
public sealed partial class AzureMonitorLogExportTests
{
    // The source ASP.NET Core starts its request activities from.
    private static readonly ActivitySource RequestSource = new("Microsoft.AspNetCore");

    // Since version 11, System.Diagnostics also sets W3C trace context level 2's "random trace id" flag on the root
    // activities it creates, so a sampled request's flags no longer equal ActivityTraceFlags.Recorded.
    [Fact]
    public Task ALogWrittenDuringASampledRequestIsExported() => AssertExportedAsync(() =>
    {
        // The rate-limited sampler decides at random per trace, so take the first request it keeps.
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var request = RequestSource.StartActivity("request", ActivityKind.Server);
            if (request is { Recorded: true })
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"Trace flags: {(int)request.ActivityTraceFlags}");
                return request;
            }

            request?.Dispose();
        }

        throw new InvalidOperationException("No request was sampled.");
    });

    // A failure must be visible even when TracesPerSecond left its request out.
    [Fact]
    public Task ALogWrittenDuringAnUnsampledRequestIsExported() => AssertExportedAsync(() =>
    {
        var request = new Activity("request").SetIdFormat(ActivityIdFormat.W3C).Start();
        Assert.False(request.Recorded);
        return request;
    });

    private static async Task AssertExportedAsync(Func<Activity> startRequest)
    {
        var ct = TestContext.Current.CancellationToken;
        var received = new ConcurrentQueue<string>();
        await using var ingestion = await StartIngestionAsync(received, ct);
        var endpoint = ingestion.Urls.Single();

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
                $"InstrumentationKey={Guid.NewGuid()};IngestionEndpoint={endpoint}/;LiveEndpoint={endpoint}/",
            // The exporter reports its own usage to Microsoft unless told not to.
            ["APPLICATIONINSIGHTS_STATSBEAT_DISABLED"] = "true",
            ["APPLICATIONINSIGHTS_SDKSTATS_DISABLED"] = "true",
        });
        builder.AddServiceDefaults();
        using var host = builder.Build();
        // The exporters are attached by a hosted service.
        await host.StartAsync(ct);

        var marker = $"in-request-warning-{Guid.NewGuid():N}";
        using (startRequest())
        {
            LogMarker(host.Services.GetRequiredService<ILogger<AzureMonitorLogExportTests>>(), marker);
        }

        Assert.True(host.Services.GetRequiredService<LoggerProvider>().ForceFlush(10_000));
        Assert.Contains(received, body => body.Contains(marker, StringComparison.Ordinal));
        await host.StopAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Marker}")]
    private static partial void LogMarker(ILogger logger, string marker);

    private static async Task<WebApplication> StartIngestionAsync(ConcurrentQueue<string> received, CancellationToken ct)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.Run(async context =>
        {
            await using var body = context.Request.Headers.ContentEncoding == "gzip"
                ? new GZipStream(context.Request.Body, CompressionMode.Decompress)
                : context.Request.Body;
            using var reader = new StreamReader(body);
            received.Enqueue(await reader.ReadToEndAsync(context.RequestAborted));
            await context.Response.WriteAsJsonAsync(
                new { itemsReceived = 1, itemsAccepted = 1, errors = Array.Empty<object>() }, context.RequestAborted);
        });
        await app.StartAsync(ct);
        return app;
    }
}
