using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>
/// The API with its production authentication (not the test scheme), signing in at an in-memory identity provider
/// (<c>sign-in-sessions</c>). The token endpoint answers what <see cref="AccessToken"/> and <see cref="IdToken"/> build.
/// </summary>
public sealed class SignInApi : IAsyncDisposable
{
    public const string WebApp = "https://web.example";
    public const string ClientId = "web-client";
    public const string Issuer = "https://issuer.example/v2.0";
    private const string Audience = "api://tacticus-planner-api-test";

    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test" };

    private readonly PlannerApiFactory factory = new();
    private readonly WebApplicationFactory<Program> host;
    private string? nonce;

    internal RecordingProductAnalytics Analytics => factory.Analytics;

    public SignInApi(params (string Key, string Value)[] settings)
    {
        var configuration = new OpenIdConnectConfiguration
        {
            Issuer = Issuer,
            AuthorizationEndpoint = "https://issuer.example/authorize",
            TokenEndpoint = "https://issuer.example/token",
            EndSessionEndpoint = "https://issuer.example/logout",
        };
        configuration.SigningKeys.Add(SigningKey);

        factory.ExtraServices = services =>
        {
            services.Configure<AuthenticationOptions>(options =>
            {
                options.DefaultScheme = SessionAuthentication.SelectorScheme;
                options.DefaultAuthenticateScheme = null;
                options.DefaultChallengeScheme = null;
            });
            services.Configure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme, options => options.Configuration = configuration);
            services.Configure<OpenIdConnectOptions>(SessionAuthentication.EntraScheme, options =>
            {
                options.Configuration = configuration;
                options.BackchannelHttpHandler = new TokenEndpoint(this);
            });
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ILoggerProvider>(Logs);
        };
        host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SignIn:ClientId", ClientId);
            builder.UseSetting("SignIn:ClientSecret", "secret");
            builder.UseSetting("SignIn:ApiScope", "api://planner/access_as_user");
            builder.UseSetting("SignIn:ApiBaseUrl", "https://api.example");
            builder.UseSetting("SignIn:WebAppUrl", WebApp);
            builder.UseSetting("FeatureManagement:SignInSessions", "true");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });
    }

    public ShiftedClock Clock { get; } = new();

    public RecordedLogs Logs { get; } = new();

    public IServiceProvider Services => host.Services;

    public string Subject { get; set; } = $"subject-{Guid.NewGuid():N}";

    public Dictionary<string, object?> AccessTokenOverrides { get; } = [];

    public Dictionary<string, object?> IdTokenOverrides { get; } = [];

    /// <summary>When set, redeeming the code answers 401 with this body.</summary>
    public string? TokenError { get; set; }

    public Dictionary<string, string> LastTokenRequest { get; private set; } = [];

    /// <summary>One browser: keeps cookies, does not follow redirects.</summary>
    public HttpClient Browser(bool sendHeader = true)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (sendHeader)
        {
            client.DefaultRequestHeaders.Add(SessionAuthentication.RequestHeader, "1");
        }

        return client;
    }

    /// <summary>A client with no cookie jar, for replaying a copied cookie.</summary>
    public HttpClient WithCookie(string cookie, bool sendHeader = true)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        if (sendHeader)
        {
            client.DefaultRequestHeaders.Add(SessionAuthentication.RequestHeader, "1");
        }

        return client;
    }

    /// <summary>Starts a sign-in and returns the parameters sent to the identity provider.</summary>
    public async Task<Dictionary<string, string>> StartAsync(HttpClient browser, string query = "")
    {
        var response = await browser.GetAsync($"/api/v1/auth/login{query}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.Equal("https://issuer.example/authorize", location.GetLeftPart(UriPartial.Path));
        var parameters = QueryHelpers.ParseQuery(location.Query).ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
        nonce = parameters["nonce"];
        return parameters;
    }

    public async Task<HttpResponseMessage> SignInAsync(HttpClient browser, string query = "")
    {
        var request = await StartAsync(browser, query);
        return await CallbackAsync(browser, request, "code=one-time-code");
    }

    public static Task<HttpResponseMessage> CallbackAsync(
        HttpClient browser, Dictionary<string, string> request, string answer) =>
        browser.GetAsync(
            $"{SessionAuthentication.CallbackPath}?{answer}&state={Uri.EscapeDataString(request["state"])}",
            TestContext.Current.CancellationToken);

    public string AccessToken() => Sign(Audience, new Dictionary<string, object>
    {
        ["sub"] = Subject,
        ["oid"] = "11111111-1111-1111-1111-111111111111",
        ["tid"] = "22222222-2222-2222-2222-222222222222",
        ["scp"] = "access_as_user",
        ["name"] = "Player",
        ["preferred_username"] = "player@example.com",
    }, AccessTokenOverrides);

    public async Task<T> WithDbAsync<T>(Func<PlannerDbContext, Task<T>> read)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<PlannerDbContext>());
    }

    public async ValueTask DisposeAsync()
    {
        await host.DisposeAsync();
        await factory.DisposeAsync();
    }

    private string IdToken() => Sign(ClientId, new Dictionary<string, object>
    {
        // Pairwise per audience, as Entra issues it: a session must never be keyed by this one.
        ["sub"] = $"web-{Subject}",
        ["nonce"] = nonce!,
        ["email"] = "player@example.com",
        ["login_hint"] = "opaque-hint",
    }, IdTokenOverrides);

    private static string Sign(string audience, Dictionary<string, object> claims, Dictionary<string, object?> overrides)
    {
        foreach (var (key, value) in overrides)
        {
            if (value is null)
            {
                claims.Remove(key);
            }
            else
            {
                claims[key] = value;
            }
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = claims.Remove("aud", out var overridden) ? (string)overridden : audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    private sealed class TokenEndpoint(SignInApi api) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            api.LastTokenRequest = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken))
                .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
            var body = JsonSerializer.Serialize(new
            {
                token_type = "Bearer",
                expires_in = 3600,
                access_token = api.AccessToken(),
                id_token = api.IdToken(),
            });
            return new HttpResponseMessage(api.TokenError is null ? HttpStatusCode.OK : HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(api.TokenError ?? body, Encoding.UTF8, "application/json"),
            };
        }
    }

    /// <summary>Everything the API logs, exceptions included.</summary>
    public sealed class RecordedLogs : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> lines = new();

        public IReadOnlyCollection<string> Lines => lines;

        public ILogger CreateLogger(string categoryName) => new Recorder(lines);

        public void Dispose() { }

        private sealed class Recorder(ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue($"{formatter(state, exception)} {exception}");
        }
    }

    /// <summary>The real clock, moved forward by a test.</summary>
    public sealed class ShiftedClock : TimeProvider
    {
        private readonly PostgresPrecisionTimeProvider inner = new();

        public TimeSpan Shift { get; set; }

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow() + Shift;
    }
}
