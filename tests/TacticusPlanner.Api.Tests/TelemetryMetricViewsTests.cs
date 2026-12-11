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
        var exported = new HashSet<string>();

        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        // The meter provider owns (and disposes) the reader and its exporter.
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics
            .AddMeter(MeterName)
            .AddReader(new BaseExportingMetricReader(new CollectingExporter(exported))));
        using (var host = builder.Build())
        {
            var provider = host.Services.GetRequiredService<MeterProvider>();
            using var meter = new Meter(MeterName);
            foreach (var name in ServiceDefaultsExtensions.UnusedMetrics.Concat(kept))
            {
                meter.CreateCounter<long>(name).Add(1);
            }

            Assert.True(provider.ForceFlush());
        }

        Assert.Empty(exported.Intersect(ServiceDefaultsExtensions.UnusedMetrics));
        Assert.Superset(kept.ToHashSet(), exported);
    }
}
