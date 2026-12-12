using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using TacticusPlanner.ServiceDefaults;
using ServiceDefaultsExtensions = TacticusPlanner.ServiceDefaults.Extensions;

namespace TacticusPlanner.Api.Tests;

/// <summary>Records every metric through the ServiceDefaults meter provider to check which streams would reach
/// Azure Monitor.</summary>
public sealed class TelemetryMetricViewsTests
{
    private const string MeterName = "TelemetryMetricViewsTests";

    private sealed class CollectingExporter(HashSet<string> exported) : BaseExporter<Metric>
    {
        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                exported.Add(metric.Name);
            }

            return ExportResult.Success;
        }
    }

    [Fact]
    public void MetricsThatRepeatRequestAndDependencyTelemetryAreDropped()
    {
        // The streams that filled prod's AppMetrics table; the request, dependency and ingress telemetry cover them.
        Assert.Equal(
            [
                "http.client.open_connections",
                "http.client.active_requests",
                "aspnetcore.routing.match_attempts",
                "http.server.request.duration",
                "http.server.active_requests",
                "http.client.request.duration",
                "dotnet.gc.last_collection.heap.size",
                "dotnet.gc.last_collection.heap.fragmentation.size",
            ],
            ServiceDefaultsExtensions.UnusedMetrics);
    }

    [Fact]
    public void UnusedMetricsAreNotExportedAndOthersAre()
    {
        string[] kept = ["dotnet.gc.collections", "dotnet.process.memory.working_set", "db.client.operation.duration"];

        var exported = Export(otlpEndpoint: null, ServiceDefaultsExtensions.UnusedMetrics.Concat(kept));

        Assert.Empty(exported.Intersect(ServiceDefaultsExtensions.UnusedMetrics));
        Assert.Superset(kept.ToHashSet(), exported);
    }

    [Fact]
    public void NothingIsDroppedWhenTheLocalDashboardIsAttached()
    {
        // A closed loopback port: the OTLP exporter's own exports fail, which doesn't affect the collecting reader.
        var exported = Export(otlpEndpoint: "http://127.0.0.1:9", ServiceDefaultsExtensions.UnusedMetrics);

        Assert.Superset(ServiceDefaultsExtensions.UnusedMetrics.ToHashSet(), exported);
    }

    /// <summary>Records one value for each of <paramref name="names"/> through the ServiceDefaults meter provider, with
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> set to <paramref name="otlpEndpoint"/>, and returns the names exported.</summary>
    private static HashSet<string> Export(string? otlpEndpoint, IEnumerable<string> names)
    {
        var exported = new HashSet<string>();
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] = otlpEndpoint;
        builder.AddServiceDefaults();
        // The meter provider disposes the reader too; disposing it again is a no-op.
        using var reader = new BaseExportingMetricReader(new CollectingExporter(exported));
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics
            .AddMeter(MeterName)
            .AddReader(reader));
        using (var host = builder.Build())
        {
            // Resolving the provider builds it and attaches the reader.
            host.Services.GetRequiredService<MeterProvider>();
            using var meter = new Meter(MeterName);
            foreach (var name in names)
            {
                meter.CreateCounter<long>(name).Add(1);
            }

            // With an OTLP endpoint the flush reports that exporter's failure, so only the collecting reader is
            // flushed for the check.
            Assert.True(reader.Collect());
        }

        return exported;
    }
}
