namespace TacticusPlanner.Api.Features.Guilds;

public static class DependencyInjection
{
    public static IServiceCollection AddGuildsFeature(
        this IServiceCollection services,
        IHostEnvironment environment,
        IConfiguration configuration)
    {
        services.AddScoped<GuildSyncService>();
        services.AddScoped<GuildClaimEvaluator>();
        services.AddScoped<GuildPlayerRegistry>();
        services.AddScoped<GuildRaidStatusService>();
        services.AddSingleton<GuildRaidRefreshCoordinator>();
        services.AddScoped<GuildRaidPastSeasonReader>();
        services.AddScoped<GuildRaidEndedSeasonService>();
        services.AddScoped<GuildRaidSeasonSummarizer>();
        services.AddScoped<GuildRaidSeasonLoader>();
        services.AddSingleton<GuildRaidSeasonLoadCoordinator>();
        services.AddScoped<GuildRosterRefreshService>();
        services.AddScoped<PlayerData.IPlayerDataSyncDefaultStep, GuildClaimSyncStep>();

        // Development switches are never bound in Production: there they keep their defaults (off).
        services.AddOptions<GuildDevelopmentOptions>();
        services.AddSingleton<GuildDevelopmentRoles>();
        services.AddSingleton<GuildDevelopmentSwitches>();
        if (!environment.IsProduction())
        {
            services.Configure<GuildDevelopmentOptions>(configuration.GetSection(GuildDevelopmentOptions.SectionName));
        }

        return services;
    }
}
