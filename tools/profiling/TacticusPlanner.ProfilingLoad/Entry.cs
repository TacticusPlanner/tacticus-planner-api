using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace TacticusPlanner.ProfilingLoad;

/// <summary>
/// Starts a fake Tacticus API on <c>--stub-port</c> and, unless <c>--stub-only</c>, drives ProfilingHost with prod's
/// request mix. See ../README.md for the options.
/// </summary>
internal static class Entry
{
    public static async Task<int> Main(string[] args)
    {
        var options = LoadOptions.Parse(args);
        var playerJson = options.PlayerJson ?? FindSamplePlayer();
        if (playerJson is null || !File.Exists(playerJson))
        {
            Console.Error.WriteLine("Sample player response not found. Pass --player-json <path>.");
            return 1;
        }

        await using var stub = await TacticusStub.StartAsync(options.StubPort, playerJson, options.ChangeRate);
        Console.WriteLine($"Tacticus API stub on http://localhost:{options.StubPort} ({stub.VariantCount} player variants, change rate {options.ChangeRate:P0})");

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        if (options.StubOnly)
        {
            Console.WriteLine("Stub only. Ctrl+C to stop.");
            await Task.Delay(Timeout.Infinite, stop.Token).ContinueWith(_ => { }, TaskScheduler.Default);
            return 0;
        }

        using var runner = new LoadRunner(options);
        var result = await runner.RunAsync(stop.Token);
        Console.WriteLine($"Telemetry items received by the stub: {stub.TelemetryItems}");
        return result;
    }

    /// <summary>The docs repo's sample response, found from the working directory upward (the workspace layout).</summary>
    private static string? FindSamplePlayer()
    {
        for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tacticus-planner-docs", "api", "openapi", "player response.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

internal sealed record LoadOptions(
    string ApiUrl,
    int StubPort,
    string? PlayerJson,
    int Users,
    double RequestsPerSecond,
    TimeSpan Duration,
    double ChangeRate,
    string Mix,
    bool StubOnly)
{
    public static LoadOptions Parse(string[] args)
    {
        string? Get(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        double Number(string name, double fallback) =>
            Get(name) is { } value ? double.Parse(value, CultureInfo.InvariantCulture) : fallback;

        return new LoadOptions(
            ApiUrl: Get("--api") ?? "http://localhost:5180",
            StubPort: (int)Number("--stub-port", 5181),
            PlayerJson: Get("--player-json"),
            Users: (int)Number("--users", 50),
            RequestsPerSecond: Number("--rps", 30),
            Duration: TimeSpan.FromMinutes(Number("--minutes", 30)),
            ChangeRate: Number("--change-rate", 0.5),
            Mix: Get("--mix") ?? "prod",
            StubOnly: args.Contains("--stub-only"));
    }
}

/// <summary>
/// Serves <c>GET /api/v1/player</c> from the sample response with prod's upstream latency (log-normal, median ~210 ms,
/// p95 ~1.3 s, like <c>api.tacticusgame.com</c> in AppDependencies). Each key keeps returning the same variant until,
/// with probability <c>changeRate</c> per call, it moves to another one, so syncs exercise both the unchanged and the
/// changed-chunk write paths. Variants are pre-serialized, so the stub allocates little per request.
/// </summary>
internal sealed class TacticusStub : IAsyncDisposable
{
    private const double MedianMs = 210;
    private const double Sigma = 1.11;
    private const double MaxMs = 8000;

    private readonly WebApplication app;
    private readonly byte[][] variants;
    private readonly double changeRate;
    private readonly ConcurrentDictionary<string, int> currentVariant = new(StringComparer.Ordinal);

    private TacticusStub(WebApplication app, byte[][] variants, double changeRate)
    {
        this.app = app;
        this.variants = variants;
        this.changeRate = changeRate;
    }

    public int VariantCount => variants.Length;

    public static async Task<TacticusStub> StartAsync(int port, string playerJsonPath, double changeRate)
    {
        var template = JsonNode.Parse(await File.ReadAllTextAsync(playerJsonPath))!;
        var variants = Enumerable.Range(0, 32).Select(i => Variant(template, i)).ToArray();

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://localhost:{port}");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var app = builder.Build();
        var stub = new TacticusStub(app, variants, changeRate);
        app.MapGet("/api/v1/player", (Delegate)stub.PlayerAsync);
        // Application Insights ingestion and live metrics, for ProfilingHost --telemetry.
        app.MapPost("/v2.1/track", (Delegate)stub.TrackAsync);
        app.Map("/QuickPulseService.svc/{**rest}", (HttpContext context) =>
        {
            context.Response.Headers["x-ms-qps-subscribed"] = "false";
            return Results.Ok();
        });
        await app.StartAsync();
        return stub;
    }

    private async Task<IResult> PlayerAsync(HttpContext context)
    {
        var key = context.Request.Headers["X-API-KEY"].ToString();
        if (key.Length == 0)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(SampleLatencyMs()), context.RequestAborted);
        var variant = currentVariant.AddOrUpdate(
            key,
            _ => 0,
            (_, current) => Random.Shared.NextDouble() < changeRate ? (current + 1 + Random.Shared.Next(variants.Length - 1)) % variants.Length : current);
        return Results.Bytes(variants[variant], "application/json");
    }

    public long TelemetryItems => Interlocked.Read(ref telemetryItems);

    private long telemetryItems;

    /// <summary>Accepts an Application Insights batch (gzipped newline-delimited JSON) and acknowledges every item.</summary>
    private async Task<IResult> TrackAsync(HttpContext context)
    {
        Stream body = context.Request.Body;
        if (context.Request.Headers.ContentEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase))
        {
            body = new System.IO.Compression.GZipStream(body, System.IO.Compression.CompressionMode.Decompress);
        }

        var items = 0;
        using (var reader = new StreamReader(body))
        {
            while (await reader.ReadLineAsync(context.RequestAborted) is { } line)
            {
                if (line.Length > 0)
                {
                    items++;
                }
            }
        }

        Interlocked.Add(ref telemetryItems, items);
        return Results.Json(new { itemsReceived = items, itemsAccepted = items, errors = Array.Empty<object>() });
    }

    private static double SampleLatencyMs()
    {
        // Box-Muller: a standard normal, then log-normal around the median.
        var normal = Math.Sqrt(-2 * Math.Log(1 - Random.Shared.NextDouble())) * Math.Cos(2 * Math.PI * Random.Shared.NextDouble());
        return Math.Min(MaxMs, MedianMs * Math.Exp(Sigma * normal));
    }

    /// <summary>The sample with a few values shifted by <paramref name="i"/>: the player-details, characters and
    /// inventory chunks then hash differently per variant.</summary>
    private static byte[] Variant(JsonNode template, int i)
    {
        var node = template.DeepClone();
        var player = node["player"]!;
        player["details"]!["powerLevel"] = player["details"]!["powerLevel"]!.GetValue<long>() + i;
        player["details"]!["name"] = "ProfilingPlayer";
        var units = player["units"]!.AsArray();
        var unit = units[i % units.Count]!;
        unit["xp"] = unit["xp"]!.GetValue<long>() + i;
        var upgrade = player["inventory"]!["upgrades"]!.AsArray()[0]!;
        upgrade["amount"] = upgrade["amount"]!.GetValue<long>() + i;
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();
}

/// <summary>Open-loop load at a fixed rate: each tick picks a weighted endpoint and a random user. Users are
/// provisioned first (account, Tacticus key, one sync), as a real first visit would.</summary>
internal sealed class LoadRunner(LoadOptions options) : IDisposable
{
    private const int MaxInFlight = 256;

    private static readonly string[] Chunks =
    [
        "player-details", "characters", "mows", "inventory-upgrades", "inventory-items", "inventory-shards",
        "inventory", "campaign-progress", "campaign-events-progress", "live-progress", "lre-progress",
    ];

    // Share of prod AppRequests over 3 days (2026-11-27..30), excluding the ~8% of writes (goals, LE plans, event
    // shop plans) whose request bodies this generator does not build.
    private static readonly (string Name, double Weight, Func<HttpRequestMessage> Request)[] ProdMix =
    [
        ("GET player-data/{chunk}", 22.2, () => Get($"api/v1/player-data/{Chunks[Random.Shared.Next(Chunks.Length)]}")),
        ("GET goals", 17.4, () => Get("api/v1/goals")),
        ("POST player-data/sync", 6.3, () => new HttpRequestMessage(HttpMethod.Post, "api/v1/player-data/sync")),
        ("GET projects", 5.0, () => Get("api/v1/projects")),
        ("GET overrides/campaign-events-progress", 4.6, () => Get("api/v1/player-data-overrides/campaign-events-progress")),
        ("GET overrides/battle-progress", 4.6, () => Get("api/v1/player-data-overrides/battle-progress")),
        ("GET settings", 4.45, () => Get("api/v1/settings")),
        ("GET overrides/onslaught-progress", 4.4, () => Get("api/v1/player-data-overrides/onslaught-progress")),
        ("GET account", 3.8, () => Get("api/v1/account")),
        ("GET game-catalog/manifest", 3.7, () => Get("api/v1/game-catalog/manifest")),
        ("GET feature-flags", 3.2, () => Get("api/v1/feature-flags")),
        ("GET userjot-token", 3.2, () => Get("api/v1/userjot-token")),
    ];

    private readonly ConcurrentDictionary<string, EndpointStats> stats = new(StringComparer.Ordinal);
    private readonly HttpClient http = new(new SocketsHttpHandler
    {
        // Browsers ask for compressed responses; the API compresses, which is part of what it allocates.
        AutomaticDecompression = DecompressionMethods.All,
        MaxConnectionsPerServer = MaxInFlight,
    })
    {
        BaseAddress = new Uri(options.ApiUrl.TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromSeconds(60),
    };

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var mix = options.Mix switch
        {
            "prod" => ProdMix,
            "sync" => ProdMix.Where(e => e.Name.Contains("sync", StringComparison.Ordinal)).ToArray(),
            "reads" => ProdMix.Where(e => !e.Name.Contains("sync", StringComparison.Ordinal)).ToArray(),
            _ => throw new ArgumentException($"Unknown --mix {options.Mix}; use prod, sync or reads."),
        };

        Console.WriteLine($"Provisioning {options.Users} users against {http.BaseAddress} ...");
        await Parallel.ForEachAsync(Enumerable.Range(1, options.Users), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct },
            async (user, token) => await ProvisionAsync(user, token));

        Console.WriteLine($"Running mix '{options.Mix}' at {options.RequestsPerSecond} req/s for {options.Duration.TotalMinutes} min. Ctrl+C to stop early.");
        var totalWeight = mix.Sum(e => e.Weight);
        using var inFlight = new SemaphoreSlim(MaxInFlight);
        var clock = Stopwatch.StartNew();
        var nextReport = TimeSpan.FromSeconds(10);
        long sent = 0;
        try
        {
            while (clock.Elapsed < options.Duration && !ct.IsCancellationRequested)
            {
                var due = (long)(clock.Elapsed.TotalSeconds * options.RequestsPerSecond);
                for (; sent < due; sent++)
                {
                    if (!inFlight.Wait(0, CancellationToken.None))
                    {
                        Record("(dropped: too many in flight)", 0, 0);
                        continue;
                    }

                    var endpoint = Pick(mix, totalWeight);
                    _ = SendAsync(endpoint.Name, endpoint.Request(), Random.Shared.Next(1, options.Users + 1), inFlight, ct);
                }

                if (clock.Elapsed >= nextReport)
                {
                    Report(clock.Elapsed, final: false);
                    nextReport += TimeSpan.FromSeconds(10);
                }

                await Task.Delay(5, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }

        Report(clock.Elapsed, final: true);
        return 0;
    }

    private async Task ProvisionAsync(int user, CancellationToken ct)
    {
        // GET account provisions the account and profile; the key is accepted because the stub answers every key.
        using (var account = WithUser(Get("api/v1/account"), user))
        {
            (await http.SendAsync(account, ct)).EnsureSuccessStatusCode();
        }

        using (var key = WithUser(new HttpRequestMessage(HttpMethod.Put, "api/v1/account/tacticus-integration")
        {
            Content = JsonContent.Create(new { tacticusApiKey = $"profiling-key-{user}", tacticusUserId = (string?)null }),
        }, user))
        {
            (await http.SendAsync(key, ct)).EnsureSuccessStatusCode();
        }

        using var sync = WithUser(new HttpRequestMessage(HttpMethod.Post, "api/v1/player-data/sync"), user);
        (await http.SendAsync(sync, ct)).EnsureSuccessStatusCode();
    }

    private async Task SendAsync(string name, HttpRequestMessage request, int user, SemaphoreSlim inFlight, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using (request)
            using (var response = await http.SendAsync(WithUser(request, user), HttpCompletionOption.ResponseContentRead, ct))
            {
                Record(name, (int)response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            Record(name, 0, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        finally
        {
            inFlight.Release();
        }
    }

    private void Record(string name, int status, double ms) =>
        stats.GetOrAdd(name, _ => new EndpointStats()).Add(status, ms);

    private void Report(TimeSpan elapsed, bool final)
    {
        var all = stats.ToArray();
        var count = all.Sum(s => s.Value.Count);
        var failures = all.Sum(s => s.Value.Failures);
        Console.WriteLine($"[{elapsed:hh\\:mm\\:ss}] {count} requests ({count / Math.Max(1, elapsed.TotalSeconds):F1}/s), {failures} non-2xx/3xx");
        if (!final)
        {
            return;
        }

        foreach (var (name, s) in all.OrderByDescending(s => s.Value.Count))
        {
            Console.WriteLine($"  {name,-42} {s.Count,8}  p50 {s.Percentile(50),6:F0} ms  p95 {s.Percentile(95),6:F0} ms  {s.StatusSummary()}");
        }
    }

    public void Dispose() => http.Dispose();

    private static (string Name, double Weight, Func<HttpRequestMessage> Request) Pick(
        (string Name, double Weight, Func<HttpRequestMessage> Request)[] mix, double totalWeight)
    {
        var roll = Random.Shared.NextDouble() * totalWeight;
        foreach (var entry in mix)
        {
            roll -= entry.Weight;
            if (roll <= 0)
            {
                return entry;
            }
        }

        return mix[^1];
    }

    private static HttpRequestMessage Get(string path) => new(HttpMethod.Get, path);

    private static HttpRequestMessage WithUser(HttpRequestMessage request, int user)
    {
        request.Headers.Add("X-Profiling-User", $"profiling-user-{user}");
        return request;
    }

    private sealed class EndpointStats
    {
        private readonly Lock gate = new();
        private readonly List<double> durations = [];
        private readonly Dictionary<int, int> statuses = [];

        public int Count { get { lock (gate) { return durations.Count; } } }

        public int Failures { get { lock (gate) { return statuses.Where(s => s.Key is 0 or >= 400).Sum(s => s.Value); } } }

        public void Add(int status, double ms)
        {
            lock (gate)
            {
                durations.Add(ms);
                statuses[status] = statuses.GetValueOrDefault(status) + 1;
            }
        }

        public double Percentile(double p)
        {
            lock (gate)
            {
                if (durations.Count == 0)
                {
                    return 0;
                }

                var sorted = durations.Order().ToArray();
                return sorted[(int)Math.Min(sorted.Length - 1, Math.Ceiling(p / 100 * sorted.Length) - 1)];
            }
        }

        public string StatusSummary()
        {
            lock (gate)
            {
                return string.Join(" ", statuses.OrderBy(s => s.Key).Select(s => $"{(s.Key == 0 ? "err" : s.Key)}:{s.Value}"));
            }
        }
    }
}
