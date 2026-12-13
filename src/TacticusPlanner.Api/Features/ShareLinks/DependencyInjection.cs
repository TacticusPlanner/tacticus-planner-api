namespace TacticusPlanner.Api.Features.ShareLinks;

public static class DependencyInjection
{
    public static IServiceCollection AddShareLinksFeature(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ShareLinkOptions>()
            .Bind(configuration.GetSection(ShareLinkOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<ShareLinkService>();
        services.AddSingleton<PublicShareReadLimiter>();

        return services;
    }
}
