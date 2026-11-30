using Microsoft.Extensions.DependencyInjection;
using Refit;

namespace TacticusPlanner.TacticusApi;

public static class DependencyInjection
{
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
        services.AddRefitGeneratedClient<ITacticusApi>(TacticusApiJsonContext.Default)
            .ConfigureHttpClient(c => c.BaseAddress = baseUri);

        return services;
    }
}
