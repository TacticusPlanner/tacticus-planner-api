using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.ConnectedApps;
using TacticusPlanner.Domain.ConnectedApps;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Connecting AI apps (<c>connected-apps</c>).</summary>
public sealed class ConnectedAppsTests : IAsyncDisposable
{
    private readonly ConnectedAppsApi api = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => api.DisposeAsync();

    [Fact]
    public async Task APlayerConnectsClaude()
    {
        var (browser, profileId) = await api.PlayerAsync();

        Assert.Equal(
            new ConnectRequestResponse("claude", "Claude", "claude.ai"),
            await (await GetRequestAsync(browser, ConnectedAppsApi.Request(ConnectedAppsApi.Claude)))
                .Content.ReadFromJsonAsync<ConnectRequestResponse>(Ct));

        var key = await api.ConnectAsync(browser);

        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(key)).StatusCode);
        var app = Assert.Single(await ListAsync(browser));
        Assert.Equal(("claude", "Claude"), (app.Id, app.Name));
        Assert.Equal(app.ConnectedAt, app.LastUsedAt, TimeSpan.FromMinutes(1));
        var stored = Assert.Single(await StoredAsync());
        Assert.Equal(profileId, stored.ProfileId);
        Assert.Equal(AppConnection.HashKey(key), stored.KeyHash);
    }

    [Fact]
    public async Task ClaudeCodeReturnsToAnyPort()
    {
        var (browser, _) = await api.PlayerAsync();

        await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode, "http://localhost:3118/callback");
        var key = await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode, "http://127.0.0.1:40001/callback");

        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(key)).StatusCode);
    }

    [Theory]
    [InlineData("claude", "client_id", "https://evil.example/client")]
    [InlineData("claude", "client_id", null)]
    [InlineData("claude", "redirect_uri", "https://evil.example/api/mcp/auth_callback")]
    [InlineData("claude", "redirect_uri", "https://claude.ai:8443/api/mcp/auth_callback")]
    [InlineData("claude", "redirect_uri", "https://claude.ai/api/mcp/auth_callback?next=https://evil.example")]
    [InlineData("claude", "redirect_uri", "http://localhost/callback")]
    [InlineData("claude", "redirect_uri", null)]
    [InlineData("claude-code", "redirect_uri", "http://localhost:3118/elsewhere")]
    [InlineData("claude-code", "redirect_uri", "http://localhost:3118@evil.example/callback")]
    [InlineData("claude-code", "redirect_uri", "http://localhost.evil.example:3118/callback")]
    [InlineData("claude-code", "redirect_uri", "https://localhost:3118/callback")]
    [InlineData("claude", "response_type", "token")]
    [InlineData("claude", "code_challenge", null)]
    [InlineData("claude", "code_challenge", "short")]
    [InlineData("claude", "code_challenge_method", "plain")]
    [InlineData("claude", "code_challenge_method", null)]
    public async Task ARequestThatIsNotAListedAppsIsRefused(string appId, string parameter, string? value)
    {
        var (browser, _) = await api.PlayerAsync();
        var request = ConnectedAppsApi.Request(ConnectedApp.All.Single(app => app.Id == appId));
        request[parameter] = value;
        if (value is null)
        {
            request.Remove(parameter);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await GetRequestAsync(browser, request)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await ConnectedAppsApi.PostAnswerAsync(browser, ConnectedAppsApi.QueryOf(request))).StatusCode);
    }

    [Fact]
    public async Task TheMetadataSaysHowToConnect()
    {
        // Behind the ingress the request says http and another host.
        using var metadata = JsonDocument.Parse(
            await api.App.GetStringAsync("http://internal-host/.well-known/oauth-authorization-server", Ct));
        var root = metadata.RootElement;

        Assert.Equal("https://api.example/", root.GetProperty("issuer").GetString());
        Assert.Equal("https://web.example/connect", root.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://api.example/oauth/token", root.GetProperty("token_endpoint").GetString());
        Assert.Equal(["S256"], Strings(root, "code_challenge_methods_supported"));
        Assert.Equal(["none"], Strings(root, "token_endpoint_auth_methods_supported"));
        Assert.Equal(["authorization_code"], Strings(root, "grant_types_supported"));
        Assert.True(root.GetProperty("client_id_metadata_document_supported").GetBoolean());
    }

    [Fact]
    public async Task DecliningTellsTheApp()
    {
        var (browser, _) = await api.PlayerAsync();

        var returned = await ConnectedAppsApi.AnswerAsync(
            browser, ConnectedAppsApi.Request(ConnectedAppsApi.Claude), approve: false);

        Assert.StartsWith(ConnectedAppsApi.Claude.RedirectUris[0], returned, StringComparison.Ordinal);
        Assert.Equal("access_denied", ConnectedAppsApi.Parameter(returned, "error"));
        Assert.Equal("the-apps-state", ConnectedAppsApi.Parameter(returned, "state"));
        Assert.Empty(ConnectedAppsApi.Parameter(returned, "code"));
    }

    [Fact]
    public async Task OnlyASignedInPlayerWithAnAccountAnswers()
    {
        var request = ConnectedAppsApi.QueryOf(ConnectedAppsApi.Request(ConnectedAppsApi.Claude));

        Assert.Equal(
            HttpStatusCode.Unauthorized, (await ConnectedAppsApi.PostAnswerAsync(api.SignIn.Browser(), request)).StatusCode);

        api.SignIn.Subject = "no-account-yet";
        var newcomer = api.SignIn.Browser();
        await api.SignIn.SignInAsync(newcomer);
        Assert.Equal(HttpStatusCode.NotFound, (await ConnectedAppsApi.PostAnswerAsync(newcomer, request)).StatusCode);
    }

    [Theory]
    [InlineData("code", "not-a-code")]
    [InlineData("code_verifier", "another-verifier-that-is-long-enough-for-the-specification")]
    [InlineData("client_id", "https://claude.ai/oauth/claude-code-client-metadata")]
    [InlineData("redirect_uri", "http://localhost/callback")]
    public async Task ACodeWorksOnlyForTheRequestThatWasApproved(string parameter, string value)
    {
        var (browser, _) = await api.PlayerAsync();
        var form = await ConnectedAppsApi.ApprovedAsync(browser);

        await AssertRefusedAsync(new(form) { [parameter] = value });
        await AssertRefusedAsync(new(form.Where(pair => pair.Key != parameter)));

        Assert.Equal(HttpStatusCode.OK, (await api.RedeemAsync(form)).StatusCode);
    }

    [Fact]
    public async Task ACodeWorksOnceAndForTwoMinutes()
    {
        var (browser, _) = await api.PlayerAsync();
        var used = await ConnectedAppsApi.ApprovedAsync(browser);
        var late = await ConnectedAppsApi.ApprovedAsync(browser);

        Assert.Equal(HttpStatusCode.OK, (await api.RedeemAsync(used)).StatusCode);
        await AssertRefusedAsync(used);
        api.SignIn.Clock.Shift = TimeSpan.FromMinutes(3);
        await AssertRefusedAsync(late);

        Assert.Single(await StoredAsync());
    }

    [Fact]
    public async Task ACodeOfADeletedAccountIsRefused()
    {
        var (browser, _) = await api.PlayerAsync();
        var form = await ConnectedAppsApi.ApprovedAsync(browser);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/v1/account", Ct)).StatusCode);

        await AssertRefusedAsync(form);
    }

    [Fact]
    public async Task ThereIsNoOtherWayToGetAKey()
    {
        var response = await api.RedeemAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = "any" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("unsupported_grant_type", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.App.PostAsync(ConnectedAppsApi.Token, null, Ct)).StatusCode);
    }

    [Fact]
    public async Task AConnectionLasts30DaysFromItsLastUse()
    {
        var (browser, _) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);

        foreach (var day in new[] { 25, 50 })
        {
            api.SignIn.Clock.Shift = TimeSpan.FromDays(day);
            Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(key)).StatusCode);
        }

        api.SignIn.Clock.Shift = TimeSpan.FromDays(81);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(key)).StatusCode);
        Assert.Empty(await ListAsync(browser));
        // The next connection clears it.
        await api.ConnectAsync(browser);
        Assert.Single(await StoredAsync());
    }

    [Fact]
    public async Task ConnectingAndDisconnectingAreReported()
    {
        var (browser, _) = await api.PlayerAsync();
        await api.RedeemAsync(new(await ConnectedAppsApi.ApprovedAsync(browser)) { ["code_verifier"] = "wrong" });
        await api.ConnectAsync(browser);
        await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode);

        await browser.DeleteAsync("/api/v1/connected-apps/claude", Ct);
        await browser.DeleteAsync("/api/v1/connected-apps/claude", Ct);
        await browser.DeleteAsync("/api/v1/connected-apps/unknown", Ct);

        Assert.Equal(
            [new AiAppConnected(AiApp.Claude), new AiAppConnected(AiApp.ClaudeCode)],
            await api.ReportedAsync<AiAppConnected>(browser));
        Assert.Equal([new AiAppDisconnected(AiApp.Claude)], await api.ReportedAsync<AiAppDisconnected>(browser));
    }

    [Fact]
    public async Task DisconnectingEndsTheAppsAccessForThisPlayerOnly()
    {
        var (browser, _) = await api.PlayerAsync();
        var first = await api.ConnectAsync(browser);
        var second = await api.ConnectAsync(browser);
        var claudeCode = await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode);
        var (otherBrowser, _) = await api.PlayerAsync();
        var other = await api.ConnectAsync(otherBrowser);
        Assert.Equal(["claude", "claude-code"], (await ListAsync(browser)).Select(app => app.Id).Order());

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/v1/connected-apps/claude", Ct)).StatusCode);

        Assert.Equal("claude-code", Assert.Single(await ListAsync(browser)).Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(second)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(claudeCode)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(other)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/v1/connected-apps/claude", Ct)).StatusCode);
    }

    [Fact]
    public async Task DeletingTheAccountDisconnectsItsApps()
    {
        var (browser, _) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/v1/account", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(key)).StatusCode);
        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task AnAppTakenOffTheListLosesItsAccess()
    {
        var (browser, _) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);
        await api.SignIn.WithDbAsync(db => db.AppConnections.IgnoreQueryFilters()
            .ExecuteUpdateAsync(setters => setters.SetProperty(connection => connection.AppId, "retired"), Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(key)).StatusCode);
    }

    [Fact]
    public async Task TurnedOffNothingAnswers()
    {
        var (browser, _) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);

        SetFlag("false");

        Assert.Equal(HttpStatusCode.NotFound, (await api.CallAsync(key)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.CallAsync(token: null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.RedeemAsync([])).StatusCode);
        foreach (var path in new[]
        {
            "/api/v1/connected-apps", "/.well-known/oauth-authorization-server", "/.well-known/oauth-protected-resource/mcp",
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(path, Ct)).StatusCode);
        }

        SetFlag("true");
        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(key)).StatusCode);
    }

    [Fact]
    public async Task WithoutTheSignInSettingsNothingAnswers()
    {
        await using var factory = new PlannerApiFactory();
        factory.ExtraSettings["FeatureManagement:ConnectedApps"] = "true";
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory, "subject");

        foreach (var path in new[] { "/api/v1/connected-apps", "/mcp", "/.well-known/oauth-authorization-server" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, Ct)).StatusCode);
        }
    }

    private void SetFlag(string value)
    {
        var configuration = (IConfigurationRoot)api.SignIn.Services.GetRequiredService<IConfiguration>();
        configuration["FeatureManagement:ConnectedApps"] = value;
        configuration.Reload();
    }

    private Task<List<AppConnection>> StoredAsync() =>
        api.SignIn.WithDbAsync(db => db.AppConnections.IgnoreQueryFilters().ToListAsync(Ct));

    private static Task<HttpResponseMessage> GetRequestAsync(HttpClient browser, Dictionary<string, string?> request) =>
        browser.GetAsync(
            $"/api/v1/connected-apps/request?request={Uri.EscapeDataString(ConnectedAppsApi.QueryOf(request))}", Ct);

    private static async Task<IReadOnlyList<ConnectedAppResponse>> ListAsync(HttpClient browser) =>
        (await browser.GetFromJsonAsync<IReadOnlyList<ConnectedAppResponse>>("/api/v1/connected-apps", Ct))!;

    private async Task AssertRefusedAsync(Dictionary<string, string> form)
    {
        var response = await api.RedeemAsync(form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("invalid_grant", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static IEnumerable<string?> Strings(JsonElement element, string property) =>
        element.GetProperty(property).EnumerateArray().Select(item => item.GetString());
}
