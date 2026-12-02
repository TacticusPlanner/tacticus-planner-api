using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Refit;

namespace TacticusPlanner.TacticusApi;

public static class DependencyInjection
{
    /// <summary>
    /// How long one call to the Tacticus API may take before it is cancelled and retried. Upstream <c>GET player</c>
    /// answers in 3.4 s at p99 and 6.6 s at p99.9.
    /// </summary>
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(8);

    /// <summary>
    /// How long a Tacticus API request may take across all its attempts, so a sync fails within this instead of the
    /// 30 s the shared HTTP client defaults allow while upstream is down.
    /// </summary>
    public static readonly TimeSpan TotalRequestTimeout = TimeSpan.FromSeconds(15);

    public static IServiceCollection AddTacticusApi(this IServiceCollection services, string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new ArgumentNullException(nameof(baseUrl), "The baseUrl cannot be null or empty.");
        }

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
        {
            throw new ArgumentException("The baseUrl must be an absolute URI.", nameof(baseUrl));
        }

        // Refit 17 has no reflection-based JSON by default; the source-generated context supplies the
        // metadata and options (Web defaults plus string enums) for every response type.
        var client = services.AddRefitGeneratedClient<ITacticusApi>(TacticusApiJsonContext.Default)
            .ConfigureHttpClient(c => c.BaseAddress = baseUri);

        // The standard handler the shared HTTP client defaults add reads one set of options for every client, so it
        // is replaced here rather than configured. RemoveAllResilienceHandlers is the documented way to override
        // ConfigureHttpClientDefaults' handler for one client; it is still marked experimental.
#pragma warning disable EXTEXP0001
        client.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        client.AddStandardResilienceHandler(options =>
        {
            options.AttemptTimeout.Timeout = AttemptTimeout;
            options.TotalRequestTimeout.Timeout = TotalRequestTimeout;
            // As in the shared defaults: retrying an unsafe method could apply it upstream twice.
            options.Retry.DisableForUnsafeHttpMethods();
        });

        return services;
    }
}
