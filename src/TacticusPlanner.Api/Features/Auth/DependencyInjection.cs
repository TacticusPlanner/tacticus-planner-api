using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Auth;

public static class DependencyInjection
{
    public static IServiceCollection AddAuthFeature(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();

        // PlannerDbContext is pooled (AddNpgsqlDbContext) and so cannot depend on a scoped service; this
        // singleton resolves the current request's profile via IHttpContextAccessor instead — see
        // ICurrentProfileProvider and PlannerDbContext.ApplyProfileQueryFilters for the global tenant-isolation
        // filters this feeds.
        services.AddSingleton<ICurrentProfileProvider, HttpContextCurrentProfileProvider>();

        var authentication = services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = configuration["Authentication:Authority"];
                options.Audience = configuration["Authentication:Audience"];
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    NameClaimType = "name",
                    RoleClaimType = "roles",
                };
            });

        if (authentication.AddSignInSessions(configuration, environment))
        {
            authentication.AddPolicyScheme(SessionAuthentication.SelectorScheme, null, options =>
                options.ForwardDefaultSelector = SessionAuthentication.SelectScheme);
            services.Configure<AuthenticationOptions>(options =>
                options.DefaultScheme = SessionAuthentication.SelectorScheme);
        }

        services
            .AddAuthorizationBuilder()
            .AddPolicy(
                AuthorizationPolicies.AccessAsUser,
                policy =>
                {
                    policy.RequireAuthenticatedUser();
                    policy.RequireClaim("sub");
                    policy.RequireAssertion(context => AuthorizationPolicies.GrantsAccessAsUser(context.User.Claims));
                }
            )
            .SetFallbackPolicy(
                new AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .Build()
            );

        return services;
    }
}
