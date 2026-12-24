using FastEndpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Api.Features.Mcp;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>Connects AI apps to a player's data (<c>connected-apps</c>) and serves them (<c>mcp-server</c>). The parts of
/// OAuth 2.1 the listed apps need: they read the metadata, open the web app's approval page, and exchange the code it
/// gives them for a key at <see cref="TokenEndpoint"/>.</summary>
public static class ConnectedAppsFeature
{
    public const string McpPath = "/mcp";

    public const string TokenPath = "/oauth/token";

    public const string ServerMetadataPath = "/.well-known/oauth-authorization-server";

    public const string ResourceMetadataPath = "/.well-known/oauth-protected-resource" + McpPath;

    /// <summary>The only access there is: reading the player's own planner data.</summary>
    public const string ReadScope = "planner.read";

    private const string McpPolicy = "Mcp";

    private static readonly PathString[] GatedPaths =
        [McpPath, "/oauth", ServerMetadataPath, "/.well-known/oauth-protected-resource"];

    public static IServiceCollection AddConnectedAppsFeature(this IServiceCollection services)
    {
        services.AddSingleton<ConnectCodes>();
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, AppKeyAuthenticationHandler>(AppKeyAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder().AddPolicy(McpPolicy, policy => policy
            .AddAuthenticationSchemes(AppKeyAuthenticationHandler.SchemeName)
            .RequireAuthenticatedUser());
        services.AddPlannerMcpServer();
        return services;
    }

    public static string ApiAddress(this SignInOptions signIn, string path) =>
        new Uri(new Uri(signIn.ApiBaseUrl), path).AbsoluteUri;

    /// <summary>Answers 404 while connecting apps is off. Call from an endpoint's <c>Configure()</c>.</summary>
    public static void RequireConnectedApps(this BaseEndpoint endpoint) =>
        endpoint.Definition.Options(route => route.AddEndpointFilter(async (context, next) =>
            await IsOnAsync(context.HttpContext) ? await next(context) : Results.NotFound()));

    /// <summary>The same for the addresses outside <c>/api/v1</c>. Goes in front of authentication, which would answer
    /// <c>/mcp</c> first.</summary>
    public static IApplicationBuilder UseConnectedAppsGate(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        if (GatedPaths.Any(path => http.Request.Path.StartsWithSegments(path)) && !await IsOnAsync(http))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(http);
    });

    public static WebApplication MapConnectedApps(this WebApplication app)
    {
        var anonymous = app.MapGroup(string.Empty).AllowAnonymous().ExcludeFromDescription();
        anonymous.MapGet(ServerMetadataPath, ServerMetadata);
        anonymous.MapGet(ResourceMetadataPath, ResourceMetadata);
        anonymous.MapPost(TokenPath, TokenEndpoint.HandleAsync);
        // Clients try to open a stream with GET and go on without one on a 405. Left unmapped, the answer would be the
        // default policy's 401, which makes them ask the player to connect again.
        anonymous.MapMethods(McpPath, [HttpMethods.Get, HttpMethods.Delete], (HttpContext http) =>
        {
            http.Response.Headers.Allow = HttpMethods.Post;
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        });

        app.MapMcp(McpPath)
            .RequireAuthorization(McpPolicy)
            .WithMcpCallRules()
            .ExcludeFromDescription();
        return app;
    }

    /// <summary>Apps are approved in the web app and call this API's public address, so <c>SignIn</c> must be configured
    /// as well as the flag being on.</summary>
    private static async Task<bool> IsOnAsync(HttpContext http) =>
        http.RequestServices.GetRequiredService<IOptions<SignInOptions>>().Value.IsConfigured
        && await http.RequestServices.GetRequiredService<IFeatureManager>()
            .IsEnabledAsync(FeatureFlags.FeatureFlags.ConnectedApps, http.RequestAborted);

    /// <summary>RFC 8414: how to connect.</summary>
    private static IResult ServerMetadata(IOptions<SignInOptions> signIn) => Results.Json(new Dictionary<string, object>
    {
        ["issuer"] = signIn.Value.ApiAddress("/"),
        ["authorization_endpoint"] = new Uri(new Uri(signIn.Value.WebAppUrl), "/connect").AbsoluteUri,
        ["token_endpoint"] = signIn.Value.ApiAddress(TokenPath),
        ["response_types_supported"] = One("code"),
        ["grant_types_supported"] = One("authorization_code"),
        ["code_challenge_methods_supported"] = One("S256"),
        ["scopes_supported"] = One(ReadScope),
        // Together these make an app identify itself with its vendor's metadata address, which ConnectedApp lists.
        ["token_endpoint_auth_methods_supported"] = One("none"),
        ["client_id_metadata_document_supported"] = true,
    });

    /// <summary>RFC 9728: who gives access to <c>/mcp</c>.</summary>
    private static IResult ResourceMetadata(IOptions<SignInOptions> signIn) => Results.Json(new Dictionary<string, object>
    {
        ["resource"] = signIn.Value.ApiAddress(McpPath),
        ["resource_name"] = Mcp.DependencyInjection.ServerTitle,
        ["authorization_servers"] = One(signIn.Value.ApiAddress("/")),
        ["scopes_supported"] = One(ReadScope),
        ["bearer_methods_supported"] = One("header"),
    });

    private static string[] One(string value) => [value];
}
