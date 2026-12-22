using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using TacticusPlanner.Api.Features.ConnectedApps;
using TacticusPlanner.Api.Features.CurrentUser;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Plays both sides of connecting an AI app (<c>connected-apps</c>): the player's browser and the app.</summary>
public sealed class ConnectedAppsApi(params (string Key, string Value)[] settings) : IAsyncDisposable
{
    public const string Mcp = "https://api.example/mcp";
    public const string Token = "https://api.example/oauth/token";
    public const string Verifier = "a-verifier-that-is-long-enough-for-the-specification";

    public static readonly ConnectedApp Claude = ConnectedApp.All.Single(app => app.Id == "claude");
    public static readonly ConnectedApp ClaudeCode = ConnectedApp.All.Single(app => app.Id == "claude-code");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SignInApi SignIn { get; } = new([("FeatureManagement:ConnectedApps", "true"), .. settings]);

    /// <summary>A client that keeps nothing: an AI vendor's server.</summary>
    public HttpClient App => field ??= SignIn.Browser(sendHeader: false);

    public ValueTask DisposeAsync() => SignIn.DisposeAsync();

    /// <summary>A signed-in player with a planner account.</summary>
    public async Task<(HttpClient Browser, ProfileId ProfileId)> PlayerAsync()
    {
        SignIn.Subject = $"subject-{Guid.NewGuid():N}";
        var browser = SignIn.Browser();
        await SignIn.SignInAsync(browser);
        var account = await browser.GetFromJsonAsync<CurrentUserResponse>("/api/v1/account", Ct);
        return (browser, ProfileId.From(account!.ApplicationUserId));
    }

    public static Dictionary<string, string?> Request(ConnectedApp app, string? redirectUri = null) => new()
    {
        ["client_id"] = app.ClientId,
        ["redirect_uri"] = redirectUri ?? app.RedirectUris[0],
        ["response_type"] = "code",
        ["scope"] = "planner.read offline_access",
        ["state"] = "the-apps-state",
        ["resource"] = Mcp,
        ["code_challenge"] = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
        ["code_challenge_method"] = "S256",
    };

    public static Task<HttpResponseMessage> AuthorizeAsync(HttpClient browser, Dictionary<string, string?> request) =>
        browser.GetAsync(QueryHelpers.AddQueryString("https://api.example/oauth/authorize", request), Ct);

    /// <summary>What the approval page is opened with.</summary>
    public static string SealedRequestOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://web.example/connect", response.Headers.Location!.GetLeftPart(UriPartial.Path));
        return Parameter(response, "request");
    }

    public static string Parameter(HttpResponseMessage response, string name) =>
        QueryHelpers.ParseQuery(response.Headers.Location!.Query)[name].ToString();

    /// <summary>Answers on the approval page and returns the address to follow.</summary>
    public static async Task<string> AnswerAsync(HttpClient browser, string request, bool approve = true)
    {
        var response = await browser.PostAsJsonAsync(
            "/api/v1/connected-apps/request", new AnswerConnectRequestRequest(request, approve), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AnswerConnectRequestResponse>(Ct))!.RedirectUrl;
    }

    /// <summary>The whole connection, from the app's first redirect to its tokens.</summary>
    public async Task<(string Access, string Refresh)> ConnectAsync(HttpClient browser, ConnectedApp? app = null, string? redirectUri = null)
    {
        app ??= Claude;
        var request = SealedRequestOf(await AuthorizeAsync(browser, Request(app, redirectUri)));
        var returned = await browser.GetAsync(await AnswerAsync(browser, request), Ct);
        Assert.StartsWith(redirectUri ?? app.RedirectUris[0], returned.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal("the-apps-state", Parameter(returned, "state"));

        return await TokensAsync(await RedeemAsync(new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = app.ClientId,
            ["redirect_uri"] = redirectUri ?? app.RedirectUris[0],
            ["code"] = Parameter(returned, "code"),
            ["code_verifier"] = Verifier,
            ["resource"] = Mcp,
        }));
    }

    public Task<HttpResponseMessage> RefreshAsync(string refreshToken, ConnectedApp? app = null) => RedeemAsync(new()
    {
        ["grant_type"] = "refresh_token",
        ["client_id"] = (app ?? Claude).ClientId,
        ["refresh_token"] = refreshToken,
        ["resource"] = Mcp,
    });

    public static async Task<(string Access, string Refresh)> TokensAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, body);
        using var json = JsonDocument.Parse(body);
        return (json.RootElement.GetProperty("access_token").GetString()!, json.RootElement.GetProperty("refresh_token").GetString()!);
    }

    public static async Task<HttpResponseMessage> CallAsync(HttpClient client, string? token, string method, object? parameters = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, Mcp)
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = parameters ?? new { } }),
            Headers = { Accept = { new("application/json"), new("text/event-stream") } },
        };
        if (token is not null)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(message, Ct);
    }

    public Task<HttpResponseMessage> CallAsync(string? token, string method = "tools/list") => CallAsync(App, token, method);

    /// <summary>Calls a tool; gives the text the model reads.</summary>
    public async Task<(bool IsError, string Text)> CallToolAsync(string token, string tool, object? arguments = null)
    {
        var response = await CallAsync(App, token, "tools/call", new { name = tool, arguments = arguments ?? new { } });
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, body);
        using var json = JsonDocument.Parse(body.Split('\n').Single(line => line.StartsWith("data: ", StringComparison.Ordinal))[6..]);
        var result = json.RootElement.GetProperty("result");
        return (
            result.TryGetProperty("isError", out var isError) && isError.GetBoolean(),
            result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }

    private async Task<HttpResponseMessage> RedeemAsync(Dictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        return await App.PostAsync(Token, content, Ct);
    }
}
