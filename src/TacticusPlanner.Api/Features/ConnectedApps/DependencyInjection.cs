using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Api.Features.Mcp;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Persistence;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace TacticusPlanner.Api.Features.ConnectedApps;

public static class DependencyInjection
{
    /// <summary>Adds the authorization server AI apps connect through (<c>connected-apps</c>) and the MCP server they
    /// call (<c>mcp-server</c>) when <c>SignIn</c> is configured. Call after the authentication feature, which shares
    /// its Data Protection keys.</summary>
    public static IServiceCollection AddConnectedAppsFeature(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddSingleton<ConnectRequests>();

        var signIn = configuration.GetSection(SignInOptions.SectionName).Get<SignInOptions>();
        if (signIn is not { IsConfigured: true })
        {
            return services;
        }

        services.AddOpenIddict()
            .AddCore(core => core.UseEntityFrameworkCore().UseDbContext<PlannerDbContext>())
            .AddServer(server => AddAuthorizationServer(server, signIn, environment))
            .AddValidation(validation =>
            {
                validation.UseLocalServer();
                validation.UseAspNetCore();
                validation.UseDataProtection();
                validation.AddAudiences(signIn.McpAddress());
                // Both make a disconnected app's next call fail.
                validation.EnableTokenEntryValidation();
                validation.EnableAuthorizationEntryValidation();
            });

        services.AddAuthentication().AddMcp(ConnectedAppsFeature.McpScheme, displayName: null!, options =>
        {
            options.ForwardAuthenticate = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
            options.ResourceMetadata = new()
            {
                Resource = signIn.McpAddress(),
                AuthorizationServers = [new Uri(signIn.ApiBaseUrl).AbsoluteUri],
                ScopesSupported = [ConnectedAppScopes.Read],
                ResourceName = Mcp.DependencyInjection.ServerTitle,
            };
        });
        services.AddAuthorizationBuilder().AddPolicy(ConnectedAppsFeature.McpPolicy, policy => policy
            .AddAuthenticationSchemes(ConnectedAppsFeature.McpScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.HasScope(ConnectedAppScopes.Read)));

        services.AddPlannerMcpServer();
        return services;
    }

    public static WebApplication MapConnectedApps(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<SignInOptions>>().Value.IsConfigured)
        {
            return app;
        }

        app.MapGet(ConnectedAppsFeature.AuthorizePath, AuthorizeEndpoint.HandleAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();
        app.MapMcp(ConnectedAppsFeature.McpPath)
            .RequireAuthorization(ConnectedAppsFeature.McpPolicy)
            .WithMcpCallRules()
            .ExcludeFromDescription();
        // Clients try to open a stream with GET and go on without one on a 405. Left unmapped, the answer would be the
        // default policy's 401, which makes them ask the player to connect again.
        app.MapMethods(
                ConnectedAppsFeature.McpPath,
                [HttpMethods.Get, HttpMethods.Delete],
                (HttpContext http) =>
                {
                    http.Response.Headers.Allow = HttpMethods.Post;
                    return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
                })
            .AllowAnonymous()
            .ExcludeFromDescription();
        return app;
    }

    private static void AddAuthorizationServer(
        OpenIddictServerBuilder server, SignInOptions signIn, IHostEnvironment environment)
    {
        server.SetIssuer(new Uri(signIn.ApiBaseUrl))
            .SetConfigurationEndpointUris(ConnectedAppsFeature.AuthorizationServerMetadataPath)
            .SetAuthorizationEndpointUris(ConnectedAppsFeature.AuthorizePath)
            .SetTokenEndpointUris(ConnectedAppsFeature.TokenPath)
            .SetRevocationEndpointUris(ConnectedAppsFeature.RevokePath)
            .SetJsonWebKeySetEndpointUris(Array.Empty<string>());

        server.AllowAuthorizationCodeFlow()
            .AllowRefreshTokenFlow()
            .RequireProofKeyForCodeExchange()
            .SetAccessTokenLifetime(TimeSpan.FromHours(1))
            // Replaced on every use, so this counts from the last one.
            .SetRefreshTokenLifetime(SessionAuthentication.Lifetime);

        server.RegisterScopes(ConnectedAppScopes.Read)
            .RegisterResources(signIn.McpAddress())
            // The address differs per environment, so the stored app list does not name it.
            .IgnoreResourcePermissions();

        // Tokens are random references to rows sealed with the Data Protection keys.
        server.UseReferenceAccessTokens()
            .UseReferenceRefreshTokens()
            .UseDataProtection();
        // OpenIddict requires both. They would only protect ID tokens, which are never issued.
        server.AddEphemeralEncryptionKey()
            .AddEphemeralSigningKey();

        server.Configure(options =>
        {
            options.Scopes.Remove(Scopes.OpenId);
            options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
        });
        server.AddEventHandler<HandleConfigurationRequestContext>(handler => handler
            // After OpenIddict's own handlers have filled it in.
            .SetOrder(int.MaxValue)
            .UseInlineHandler(context =>
            {
                // Every listed app is a public client, and AI apps connect only if the metadata says that is fine.
                context.TokenEndpointAuthenticationMethods.Clear();
                context.TokenEndpointAuthenticationMethods.Add("none");
                context.RevocationEndpointAuthenticationMethods.Clear();
                context.RevocationEndpointAuthenticationMethods.Add("none");
                // Makes an app identify itself with its vendor's metadata address, which ConnectedApp lists.
                context.Metadata["client_id_metadata_document_supported"] = true;
                return ValueTask.CompletedTask;
            }));

        var aspNetCore = server.UseAspNetCore().EnableAuthorizationEndpointPassthrough();
        if (environment.IsDevelopment())
        {
            // The local stack serves the API over http.
            aspNetCore.DisableTransportSecurityRequirement();
        }
    }
}
