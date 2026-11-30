using System.Runtime;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Testcontainers.PostgreSql;

namespace TacticusPlanner.ProfilingHost;

/// <summary>
/// Runs the real API pipeline on Kestrel for local memory profiling: production environment, real Npgsql/EF and the
/// real Refit Tacticus client (pointed at the ProfilingLoad stub), with only sign-in swapped for a header scheme.
/// Usage: <c>dotnet run -c Release -- [--port 5180] [--tacticus-url http://localhost:5181] [--connection-string ...] [--telemetry]</c>.
/// Without a connection string it starts a throwaway <c>postgres:18-alpine</c> container (Docker required).
/// </summary>
internal static class Entry
{
    public static async Task<int> Main(string[] args)
    {
        var port = int.Parse(Option(args, "--port") ?? "5180", System.Globalization.CultureInfo.InvariantCulture);
        var tacticusUrl = Option(args, "--tacticus-url") ?? "http://localhost:5181";
        var connectionString = Option(args, "--connection-string");
        var telemetryExport = args.Contains("--telemetry");
        if (telemetryExport)
        {
            // The exporter's own usage reporting goes to a fixed Microsoft endpoint; keep it off.
            Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_STATSBEAT_DISABLED", "true");
        }

        PostgreSqlContainer? postgres = null;
        if (connectionString is null)
        {
            Console.WriteLine("Starting postgres:18-alpine ...");
            postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
            await postgres.StartAsync();
            connectionString = postgres.GetConnectionString();
        }

        try
        {
            await using var factory = new ProfilingApiFactory(connectionString, tacticusUrl, telemetryExport);
            factory.UseKestrel(port);
            factory.StartServer();

            var gc = GC.GetGCMemoryInfo();
            Console.WriteLine($"API listening on http://localhost:{port} (PID {Environment.ProcessId})");
            Console.WriteLine(
                $"Runtime: {Environment.ProcessorCount} processors, server GC {GCSettings.IsServerGC}, "
                + $"concurrent {GCSettings.LatencyMode != GCLatencyMode.Batch}, "
                + $"GC available memory {gc.TotalAvailableMemoryBytes / (1024 * 1024)} MB");
            Console.WriteLine($"Tacticus API stub expected at {tacticusUrl}; telemetry export {(telemetryExport ? "to the stub" : "off")}. Ctrl+C to stop.");

            var stopped = new TaskCompletionSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                stopped.TrySetResult();
            };
            await stopped.Task;
            return 0;
        }
        finally
        {
            if (postgres is not null)
            {
                await postgres.DisposeAsync();
            }
        }
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}

internal sealed class ProfilingApiFactory(string connectionString, string tacticusUrl, bool telemetryExport)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        // The factory's default guess (<solution dir>/<assembly name>) misses the src/ folder.
        builder.UseContentRoot(ApiContentRoot());
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:planner-db"] = connectionString,
            // JwtBearer is still registered but no longer the default scheme; these only satisfy its options.
            ["Authentication:Authority"] = "https://example.ciamlogin.com/example.onmicrosoft.com/v2.0",
            ["Authentication:Audience"] = "api://tacticus-planner-api-profiling",
            ["TacticusApi:BaseUrl"] = tacticusUrl,
            ["V1Api:BaseUrl"] = "http://localhost:9",
            ["ColumnEncryption:CurrentKeyVersion"] = "v1",
            ["ColumnEncryption:Keys:v1"] = Convert.ToBase64String(new byte[32]),
            ["UserJot:ProjectSecret"] = "profiling-userjot-project-secret",
            // No PostHog, no App Configuration: nothing leaves the machine except calls to the stub.
            ["Analytics:Enabled"] = "false",
            ["Analytics:ProjectToken"] = "",
            ["Analytics:IdentityKey"] = Convert.ToBase64String([.. Enumerable.Repeat((byte)0x42, 32)]),
            ["AppConfiguration:Endpoint"] = "",
            // The load generator syncs far more often per user than real players can.
            ["RateLimiting:PlayerDataSyncPerHour"] = "1000000",
            ["RateLimiting:UpstreamFastPerMinute"] = "1000000",
            ["RateLimiting:UpstreamSlowPerHour"] = "1000000",
        };
        if (telemetryExport)
        {
            // Prod's exporter path (noise processor, 50 traces/s sampling, batching) with the ProfilingLoad stub as
            // its ingestion and live-metrics endpoint.
            settings["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
                $"InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint={tacticusUrl}/;LiveEndpoint={tacticusUrl}/";
        }

        // UseSetting, not ConfigureAppConfiguration: Program.cs reads some keys (TacticusApi:BaseUrl, the connection
        // string, AppConfiguration) while building, before the factory's app-configuration callbacks apply. Without
        // this the API would call the real Tacticus API.
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services => services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = HeaderAuthenticationHandler.SchemeName;
                options.DefaultChallengeScheme = HeaderAuthenticationHandler.SchemeName;
                options.DefaultScheme = HeaderAuthenticationHandler.SchemeName;
            })
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>(HeaderAuthenticationHandler.SchemeName, _ => { }));
    }

    private static string ApiContentRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "TacticusPlanner.Api");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("src/TacticusPlanner.Api not found above " + AppContext.BaseDirectory);
    }
}
