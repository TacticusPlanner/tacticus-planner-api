using FastEndpoints;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;
using TacticusPlanner.Api.Features.Auth.Sessions;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>Addresses, names and the on/off switch shared by the parts of <c>connected-apps</c> and <c>mcp-server</c>.
/// </summary>
public static class ConnectedAppsFeature
{
    public const string AuthorizePath = "/oauth/authorize";

    public const string TokenPath = "/oauth/token";

    public const string RevokePath = "/oauth/revoke";

    public const string AuthorizationServerMetadataPath = "/.well-known/oauth-authorization-server";

    public const string McpPath = "/mcp";

    /// <summary>Accepts connected apps' tokens, and nothing else does.</summary>
    public const string McpScheme = "Mcp";

    public const string McpPolicy = "Mcp";

    private static readonly PathString[] GatedPaths =
        [McpPath, "/oauth", AuthorizationServerMetadataPath, "/.well-known/oauth-protected-resource"];

    /// <summary>The MCP server's public address: what an app's token is issued for.</summary>
    public static string McpAddress(this SignInOptions signIn) => signIn.ApiAddress(McpPath);

    public static string ApiAddress(this SignInOptions signIn, string path) =>
        new Uri(new Uri(signIn.ApiBaseUrl), path).AbsoluteUri;

    /// <summary>Apps are approved in the web app and return through this API's public address, so <c>SignIn</c> must be
    /// configured as well as the flag being on.</summary>
    public static async Task<bool> IsOnAsync(HttpContext http) =>
        http.RequestServices.GetRequiredService<IOptions<SignInOptions>>().Value.IsConfigured
        && await http.RequestServices.GetRequiredService<IFeatureManager>()
            .IsEnabledAsync(FeatureFlags.FeatureFlags.ConnectedApps, http.RequestAborted);

    /// <summary>Answers 404 while connecting apps is off. Call from an endpoint's <c>Configure()</c>.</summary>
    public static void RequireConnectedApps(this BaseEndpoint endpoint) =>
        endpoint.Definition.Options(route => route.AddEndpointFilter(async (context, next) =>
            await IsOnAsync(context.HttpContext) ? await next(context) : Results.NotFound()));

    /// <summary>
    /// In front of authentication, whose handlers answer the OAuth addresses themselves: closes them and
    /// <c>/mcp</c> while the feature is off, and gives these requests the API's public address. Behind the ingress they
    /// say http, and apps are told addresses built from them.
    /// </summary>
    public static IApplicationBuilder UseConnectedAppsGate(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        if (GatedPaths.Any(path => http.Request.Path.StartsWithSegments(path)))
        {
            if (!await IsOnAsync(http))
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var address = new Uri(http.RequestServices.GetRequiredService<IOptions<SignInOptions>>().Value.ApiBaseUrl);
            http.Request.Scheme = address.Scheme;
            http.Request.Host = new HostString(address.Authority);
        }

        await next(http);
    });
}
