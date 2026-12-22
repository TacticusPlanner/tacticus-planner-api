using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TacticusPlanner.Persistence;
using TacticusPlanner.Persistence.Encryption;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

public static class DependencyInjection
{
    /// <summary>Adds cookie sessions beside bearer tokens when <c>SignIn</c> is configured (<c>sign-in-sessions</c>).
    /// Returns whether it is.</summary>
    public static bool AddSignInSessions(
        this AuthenticationBuilder authentication, IConfiguration configuration, IHostEnvironment environment)
    {
        var services = authentication.Services;
        var section = configuration.GetSection(SignInOptions.SectionName);
        services.AddOptions<SignInOptions>()
            .Bind(section)
            .Validate(options => options.IsValid(), SignInOptions.ValidationFailureMessage)
            .ValidateOnStart();

        var signIn = section.Get<SignInOptions>() ?? new SignInOptions();
        if (!signIn.IsConfigured)
        {
            return false;
        }

        // The local stack serves the API over http, where a browser drops Secure cookies set by another host name.
        var secure = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        services.AddSingleton<ITicketStore, SessionTicketStore>();
        services.AddSingleton<SessionCookieManager>();
        services.AddOptions<CookieAuthenticationOptions>(SessionAuthentication.SessionScheme)
            .Configure<ITicketStore, SessionCookieManager>((options, store, cookies) =>
            {
                options.SessionStore = store;
                options.CookieManager = cookies;
            });
        services.AddScoped<EntraSignInEvents>();

        // Every replica must read the cookies another one wrote, also after a deployment.
        services.AddDataProtection()
            .SetApplicationName("tacticus-planner-api")
            .PersistKeysToDbContext<PlannerDbContext>();
        services.AddOptions<KeyManagementOptions>()
            .Configure<IColumnEncryptionService>((options, encryption) =>
                options.XmlEncryptor = new ColumnKeyXmlEncryptor(encryption));

        authentication
            .AddCookie(SessionAuthentication.SessionScheme, options =>
            {
                // __Host- makes the browser refuse the cookie from any other host of the domain; it requires Secure.
                options.Cookie.Name = environment.IsDevelopment() ? "tp-session" : "__Host-tp-session";
                options.Cookie.Path = "/";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = secure;
                options.ExpireTimeSpan = SessionAuthentication.Lifetime;
                options.SlidingExpiration = true;
                options.Events.OnCheckSlidingExpiration = context =>
                {
                    context.ShouldRenew = context.ElapsedTime > SessionAuthentication.RenewAfter;
                    return Task.CompletedTask;
                };
                // An API answers with a status; the handler's defaults redirect to a login page.
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(SessionAuthentication.EntraScheme, options =>
            {
                options.Authority = configuration["Authentication:Authority"];
                options.ClientId = signIn.ClientId;
                options.ClientSecret = signIn.ClientSecret;
                options.SignInScheme = SessionAuthentication.SessionScheme;
                options.CallbackPath = SessionAuthentication.CallbackPath;
                // Sign-out is this API's own endpoint; the handler's extra routes stay closed.
                options.RemoteSignOutPath = PathString.Empty;
                options.SignedOutCallbackPath = PathString.Empty;
                options.ResponseType = OpenIdConnectResponseType.Code;
                // Not form_post: a cross-site POST would arrive without the SameSite=Lax cookies below.
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                options.MapInboundClaims = false;
                options.SaveTokens = false;
                options.DisableTelemetry = true;
                // The defaults drop protocol claims from the principal, `iss` among them, which finds the profile.
                options.ClaimActions.Clear();
                options.Scope.Clear();
                foreach (var scope in new[] { "openid", "profile", "email", signIn.ApiScope })
                {
                    options.Scope.Add(scope);
                }

                // Creating an account waits for an email code; the defaults are 15 minutes.
                options.RemoteAuthenticationTimeout = TimeSpan.FromHours(1);
                options.ProtocolValidator.NonceLifetime = TimeSpan.FromHours(1);
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = secure;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = secure;
                options.EventsType = typeof(EntraSignInEvents);
            });

        return true;
    }
}
