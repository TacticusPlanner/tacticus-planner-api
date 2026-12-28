using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Persistence.Encryption;

namespace TacticusPlanner.Api.Tests;

/// <summary>How sign-in through the API is registered outside development (<c>sign-in-sessions</c>).</summary>
public sealed class SignInConfigurationTests
{
    [Fact]
    public void TheDeployedCookieIsLockedToTheApiHost()
    {
        using var services = Build(Configured);

        var cookie = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(SessionAuthentication.SessionScheme).Cookie;

        Assert.Equal("__Host-tp-session", cookie.Name);
        Assert.Equal(CookieSecurePolicy.Always, cookie.SecurePolicy);
        Assert.Equal(SameSiteMode.Lax, cookie.SameSite);
        Assert.True(cookie.HttpOnly);
        Assert.Equal("/", cookie.Path);
        Assert.Null(cookie.Domain);
    }

    [Fact]
    public async Task WithoutSettingsOnlyBearerTokensWork()
    {
        await using var services = Build([]);
        var schemes = services.GetRequiredService<IAuthenticationSchemeProvider>();

        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, (await schemes.GetDefaultAuthenticateSchemeAsync())!.Name);
        Assert.Null(await schemes.GetSchemeAsync(SessionAuthentication.SessionScheme));
    }

    [Fact]
    public void AMissingAddressStopsTheStart()
    {
        var settings = new Dictionary<string, string?>(Configured) { ["SignIn:WebAppUrl"] = "" };
        using var services = Build(settings);

        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<SignInOptions>>().Value);
    }

    private static readonly Dictionary<string, string?> Configured = new()
    {
        ["SignIn:ClientId"] = "client",
        ["SignIn:ClientSecret"] = "secret",
        ["SignIn:ApiScope"] = "api://planner/access_as_user",
        ["SignIn:ApiBaseUrl"] = "https://api.example",
        ["SignIn:WebAppUrl"] = "https://web.example",
    };

    private static ServiceProvider Build(Dictionary<string, string?> settings) =>
        new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IColumnEncryptionService>(new AesGcmColumnEncryptionService(Options.Create(new ColumnEncryptionOptions())))
            .AddAuthFeature(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new ProductionEnvironment())
            .BuildServiceProvider();

    private sealed class ProductionEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
