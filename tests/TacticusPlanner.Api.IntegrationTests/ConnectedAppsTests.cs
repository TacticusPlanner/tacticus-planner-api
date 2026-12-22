using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.EntityFrameworkCore.Models;
using TacticusPlanner.Api.Features.ConnectedApps;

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
        var (browser, _) = await api.PlayerAsync();
        var request = ConnectedAppsApi.SealedRequestOf(
            await ConnectedAppsApi.AuthorizeAsync(browser, ConnectedAppsApi.Request(ConnectedAppsApi.Claude)));

        Assert.Equal(
            new ConnectRequestResponse("claude", "Claude", "claude.ai"),
            await browser.GetFromJsonAsync<ConnectRequestResponse>(
                $"/api/v1/connected-apps/request?request={Uri.EscapeDataString(request)}", Ct));

        var (access, refresh) = await api.ConnectAsync(browser);

        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(access)).StatusCode);
        var app = Assert.Single(await ListAsync(browser));
        Assert.Equal(("claude", "Claude"), (app.Id, app.Name));
        Assert.Equal(app.ConnectedAt, app.LastUsedAt, TimeSpan.FromMinutes(1));
        await api.SignIn.WithDbAsync(async db =>
        {
            var tokens = await db.Set<OpenIddictEntityFrameworkCoreToken>().ToListAsync(Ct);
            Assert.DoesNotContain(tokens, token => token.ReferenceId == access || token.ReferenceId == refresh
                || token.Payload!.Contains(access, StringComparison.Ordinal) || token.Payload.Contains(refresh, StringComparison.Ordinal));
            return tokens;
        });
    }

    [Fact]
    public async Task ClaudeCodeReturnsToAnyPort()
    {
        var (browser, _) = await api.PlayerAsync();

        await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode, "http://localhost:3118/callback");
        var (access, _) = await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode, "http://127.0.0.1:40001/callback");

        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(access)).StatusCode);
    }

    [Fact]
    public async Task ARequestThatIsNotAListedAppsIsRefused()
    {
        // Not redirected: the address, or the app, is not one we know.
        await AssertStaysAsync("client_id", "https://evil.example/client");
        await AssertStaysAsync("redirect_uri", "https://evil.example/api/mcp/auth_callback");
        await AssertStaysAsync("redirect_uri", "http://localhost/callback");
        await AssertStaysAsync("code_challenge", null);
        await AssertStaysAsync("code_challenge_method", "plain");
        await AssertStaysAsync("resource", "https://evil.example/mcp");

        async Task AssertStaysAsync(string parameter, string? value)
        {
            var request = ConnectedAppsApi.Request(ConnectedAppsApi.Claude);
            request[parameter] = value;
            if (value is null)
            {
                request.Remove(parameter);
            }

            var response = await ConnectedAppsApi.AuthorizeAsync(api.App, request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task TheMetadataSaysHowToConnect()
    {
        using var metadata = JsonDocument.Parse(
            await api.App.GetStringAsync("http://internal-host/.well-known/oauth-authorization-server", Ct));
        var root = metadata.RootElement;

        Assert.Equal("https://api.example/", root.GetProperty("issuer").GetString());
        Assert.Equal("https://api.example/oauth/authorize", root.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://api.example/oauth/token", root.GetProperty("token_endpoint").GetString());
        Assert.Equal("https://api.example/oauth/revoke", root.GetProperty("revocation_endpoint").GetString());
        Assert.Equal(["S256"], Strings(root, "code_challenge_methods_supported"));
        Assert.Equal(["none"], Strings(root, "token_endpoint_auth_methods_supported"));
        Assert.Equal(["offline_access", "planner.read"], Strings(root, "scopes_supported").Order());
        Assert.True(root.GetProperty("client_id_metadata_document_supported").GetBoolean());
    }

    [Fact]
    public async Task DecliningTellsTheApp()
    {
        var (browser, _) = await api.PlayerAsync();
        var request = ConnectedAppsApi.SealedRequestOf(
            await ConnectedAppsApi.AuthorizeAsync(browser, ConnectedAppsApi.Request(ConnectedAppsApi.Claude)));

        var response = await browser.GetAsync(await ConnectedAppsApi.AnswerAsync(browser, request, approve: false), Ct);

        Assert.StartsWith(ConnectedAppsApi.Claude.RedirectUris[0], response.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal("access_denied", ConnectedAppsApi.Parameter(response, "error"));
        Assert.Equal("the-apps-state", ConnectedAppsApi.Parameter(response, "state"));
        Assert.Empty(await ListAsync(browser));
    }

    [Fact]
    public async Task AnApprovalCountsForItsOwnRequestAndForTwoMinutes()
    {
        var (browser, _) = await api.PlayerAsync();
        var request = ConnectedAppsApi.SealedRequestOf(
            await ConnectedAppsApi.AuthorizeAsync(browser, ConnectedAppsApi.Request(ConnectedAppsApi.Claude)));
        var approved = await ConnectedAppsApi.AnswerAsync(browser, request);

        // Asked again, without a code.
        ConnectedAppsApi.SealedRequestOf(await browser.GetAsync(approved.Replace("the-apps-state", "another", StringComparison.Ordinal), Ct));
        api.SignIn.Clock.Shift = TimeSpan.FromMinutes(3);
        ConnectedAppsApi.SealedRequestOf(await browser.GetAsync(approved, Ct));
    }

    [Fact]
    public async Task OnlyASignedInPlayerWithAnAccountAnswersALiveRequest()
    {
        var (browser, _) = await api.PlayerAsync();
        var request = ConnectedAppsApi.SealedRequestOf(
            await ConnectedAppsApi.AuthorizeAsync(browser, ConnectedAppsApi.Request(ConnectedAppsApi.Claude)));

        Assert.Equal(HttpStatusCode.Unauthorized, await PostAnswerAsync(api.SignIn.Browser(), request));

        api.SignIn.Subject = "no-account-yet";
        var newcomer = api.SignIn.Browser();
        await api.SignIn.SignInAsync(newcomer);
        Assert.Equal(HttpStatusCode.NotFound, await PostAnswerAsync(newcomer, request));

        Assert.Equal(HttpStatusCode.NotFound, await PostAnswerAsync(browser, request + "x"));
        Assert.Equal(HttpStatusCode.NotFound, await PostAnswerAsync(browser, null));
        api.SignIn.Clock.Shift = TimeSpan.FromMinutes(61);
        Assert.Equal(HttpStatusCode.NotFound, await PostAnswerAsync(browser, request));
    }

    [Fact]
    public async Task AConnectionLasts90DaysFromItsLastUse()
    {
        var (browser, _) = await api.PlayerAsync();
        var (access, refresh) = await api.ConnectAsync(browser);

        api.SignIn.Clock.Shift = TimeSpan.FromHours(2);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(access)).StatusCode);

        foreach (var day in new[] { 80, 160 })
        {
            api.SignIn.Clock.Shift = TimeSpan.FromDays(day);
            (access, refresh) = await ConnectedAppsApi.TokensAsync(await api.RefreshAsync(refresh));
            Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(access)).StatusCode);
        }

        api.SignIn.Clock.Shift = TimeSpan.FromDays(251);
        await AssertRefusedAsync(await api.RefreshAsync(refresh));
        // Signs in again: the browser's own session has ended too.
        await api.SignIn.SignInAsync(browser);
        Assert.Empty(await ListAsync(browser));
    }

    [Fact]
    public async Task DisconnectingEndsTheAppsAccessForThisPlayerOnly()
    {
        var (browser, _) = await api.PlayerAsync();
        var (access, refresh) = await api.ConnectAsync(browser);
        var second = await api.ConnectAsync(browser);
        var claudeCode = await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode);
        var (otherBrowser, _) = await api.PlayerAsync();
        var other = await api.ConnectAsync(otherBrowser);
        Assert.Equal(["claude", "claude-code"], (await ListAsync(browser)).Select(app => app.Id).Order());

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/v1/connected-apps/claude", Ct)).StatusCode);

        Assert.Equal("claude-code", Assert.Single(await ListAsync(browser)).Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(access)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(second.Access)).StatusCode);
        await AssertRefusedAsync(await api.RefreshAsync(refresh));
        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(claudeCode.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(other.Access)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/v1/connected-apps/claude", Ct)).StatusCode);
    }

    [Fact]
    public async Task DeletingTheAccountDisconnectsItsApps()
    {
        var (browser, profileId) = await api.PlayerAsync();
        var (access, refresh) = await api.ConnectAsync(browser);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/v1/account", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(access)).StatusCode);
        await AssertRefusedAsync(await api.RefreshAsync(refresh));
        Assert.Equal(0, await api.SignIn.WithDbAsync(db => db.ConnectionsOf(profileId).CountAsync(Ct)));
        Assert.Equal(0, await api.SignIn.WithDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreToken>().CountAsync(Ct)));
    }

    [Fact]
    public async Task ANewConnectionClearsOldRows()
    {
        var (browser, _) = await api.PlayerAsync();
        await api.ConnectAsync(browser);
        api.SignIn.Clock.Shift = TimeSpan.FromDays(120);
        await api.SignIn.SignInAsync(browser);

        await api.ConnectAsync(browser);

        Assert.Equal(1, await api.SignIn.WithDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>().CountAsync(Ct)));
    }

    [Fact]
    public async Task TurnedOffNothingAnswers()
    {
        var (browser, _) = await api.PlayerAsync();
        var (access, _) = await api.ConnectAsync(browser);

        SetFlag("false");

        Assert.Equal(HttpStatusCode.NotFound, (await api.CallAsync(access)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.CallAsync(token: null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/v1/connected-apps", Ct)).StatusCode);
        foreach (var path in new[]
        {
            "/oauth/authorize", "/oauth/token", "/.well-known/oauth-authorization-server", "/.well-known/oauth-protected-resource/mcp",
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(path, Ct)).StatusCode);
        }

        SetFlag("true");
        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(access)).StatusCode);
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

    private static async Task<IReadOnlyList<ConnectedAppResponse>> ListAsync(HttpClient browser) =>
        (await browser.GetFromJsonAsync<IReadOnlyList<ConnectedAppResponse>>("/api/v1/connected-apps", Ct))!;

    private static async Task<HttpStatusCode> PostAnswerAsync(HttpClient browser, string? request) =>
        (await browser.PostAsJsonAsync("/api/v1/connected-apps/request", new AnswerConnectRequestRequest(request, true), Ct)).StatusCode;

    private static async Task AssertRefusedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("invalid_grant", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static IEnumerable<string?> Strings(JsonElement element, string property) =>
        element.GetProperty(property).EnumerateArray().Select(item => item.GetString());
}
