using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.ConnectedApps;
using TacticusPlanner.Api.Features.CurrentUser;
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

    /// <summary>What analytics was told about the player.</summary>
    internal async Task<IReadOnlyList<T>> ReportedAsync<T>(HttpClient browser) where T : ProductEvent
    {
        var account = await browser.GetFromJsonAsync<CurrentUserResponse>("/api/v1/account", Ct);
        return SignIn.Analytics.GetReported<T>(account!.AnalyticsId);
    }

    public static Dictionary<string, string?> Request(ConnectedApp app, string? redirectUri = null) => new()
    {
        ["client_id"] = app.ClientId,
        ["redirect_uri"] = redirectUri ?? app.RedirectUris[0],
        ["response_type"] = "code",
        ["scope"] = "planner.read",
        ["state"] = "the-apps-state",
        ["resource"] = Mcp,
        ["code_challenge"] = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
        ["code_challenge_method"] = "S256",
    };

    /// <summary>The query an app opens the approval page with.</summary>
    public static string QueryOf(Dictionary<string, string?> request) => QueryHelpers.AddQueryString(string.Empty, request);

    public static string Parameter(string address, string name) =>
        QueryHelpers.ParseQuery(new Uri(address).Query).GetValueOrDefault(name).ToString();

    public static Task<HttpResponseMessage> PostAnswerAsync(HttpClient browser, string? request, bool approve = true) =>
        browser.PostAsJsonAsync("/api/v1/connected-apps/request", new AnswerConnectRequestRequest(request, approve), Ct);

    /// <summary>Answers on the approval page and returns the app's address to follow.</summary>
    public static async Task<string> AnswerAsync(HttpClient browser, Dictionary<string, string?> request, bool approve = true)
    {
        var response = await PostAnswerAsync(browser, QueryOf(request), approve);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AnswerConnectRequestResponse>(Ct))!.RedirectUrl;
    }

    /// <summary>What the app sends to collect its key.</summary>
    public static async Task<Dictionary<string, string>> ApprovedAsync(HttpClient browser, ConnectedApp? app = null, string? redirectUri = null)
    {
        app ??= Claude;
        var returned = await AnswerAsync(browser, Request(app, redirectUri));
        Assert.StartsWith(redirectUri ?? app.RedirectUris[0], returned, StringComparison.Ordinal);
        Assert.Equal("the-apps-state", Parameter(returned, "state"));
        return new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = app.ClientId,
            ["redirect_uri"] = redirectUri ?? app.RedirectUris[0],
            ["code"] = Parameter(returned, "code"),
            ["code_verifier"] = Verifier,
            ["resource"] = Mcp,
        };
    }

    public async Task<HttpResponseMessage> RedeemAsync(Dictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        return await App.PostAsync(Token, content, Ct);
    }

    /// <summary>The whole connection; gives the app's key.</summary>
    public async Task<string> ConnectAsync(HttpClient browser, ConnectedApp? app = null, string? redirectUri = null)
    {
        var response = await RedeemAsync(await ApprovedAsync(browser, app, redirectUri));
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("Bearer", json.RootElement.GetProperty("token_type").GetString());
        return json.RootElement.GetProperty("access_token").GetString()!;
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
}
