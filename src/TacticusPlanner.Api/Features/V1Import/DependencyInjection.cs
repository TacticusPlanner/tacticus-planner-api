namespace TacticusPlanner.Api.Features.V1Import;

public static class DependencyInjection
{
    public static IServiceCollection AddV1ImportFeature(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<V1GoalImportService>();
        services.AddScoped<V1LegendaryEventImportService>();
        services.AddScoped<V1RosterSnapshotImportService>();
        services.AddScoped<V1TeamImportService>();
        services.AddScoped<V1UnitTileSettingsImport>();
        services.AddScoped<V1PlanningSettingsImport>();
        services.AddTacticusV1Client(
            configuration["V1Api:BaseUrl"],
            configuration["V1Api:FunctionsKey"]
        );

        return services;
    }
}
