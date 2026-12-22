using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>
/// Carries an app's authorization request through the approval page in the web app and back (<c>connected-apps</c>).
/// Nothing is stored: both values are sealed with the Data Protection keys the replicas share.
/// </summary>
public sealed class ConnectRequests(IDataProtectionProvider protection, TimeProvider time)
{
    public const string ApprovalParameter = "approval";

    /// <summary>Signing in, or creating an account first, can take a while.</summary>
    private static readonly TimeSpan RequestLifetime = TimeSpan.FromHours(1);

    /// <summary>The browser follows the approval at once.</summary>
    private static readonly TimeSpan AnswerLifetime = TimeSpan.FromMinutes(2);

    private readonly IDataProtector requests = protection.CreateProtector("connected-apps.request");
    private readonly IDataProtector answers = protection.CreateProtector("connected-apps.answer");

    /// <summary>The app's own parameters: the request's query without the player's answer.</summary>
    public static string QueryOf(HttpRequest request) => QueryString.Create(
        request.Query.Where(pair => pair.Key != ApprovalParameter)).ToUriComponent();

    public string SealRequest(string query) => Seal(requests, new SealedRequest(query, time.GetUtcNow() + RequestLifetime));

    /// <summary>Null when the value is not ours, was altered, has expired, or names an app that is no longer listed.</summary>
    public ConnectRequest? OpenRequest(string? value)
    {
        if (Open<SealedRequest>(requests, value) is not { } request || request.ExpiresAt < time.GetUtcNow())
        {
            return null;
        }

        var parameters = QueryHelpers.ParseQuery(request.Query);
        var clientId = parameters["client_id"].ToString();
        return ConnectedApp.All.FirstOrDefault(app => app.ClientId == clientId) is { } connectedApp
            ? new ConnectRequest(
                request.Query,
                connectedApp,
                parameters.TryGetValue("redirect_uri", out var redirectUri) ? redirectUri.ToString() : connectedApp.RedirectUris[0])
            : null;
    }

    public string SealAnswer(string query, ProfileId profileId, bool approved) => Seal(
        answers, new SealedAnswer(query, profileId.Value, approved, time.GetUtcNow() + AnswerLifetime));

    /// <summary>Null unless the player gave this answer to exactly <paramref name="query"/>.</summary>
    public ConnectAnswer? OpenAnswer(string? value, string query) =>
        Open<SealedAnswer>(answers, value) is { } answer && answer.ExpiresAt >= time.GetUtcNow() && answer.Query == query
            ? new ConnectAnswer(ProfileId.From(answer.ProfileId), answer.Approved)
            : null;

    private static string Seal<T>(IDataProtector protector, T value) => protector.Protect(JsonSerializer.Serialize(value));

    private static T? Open<T>(IDataProtector protector, string? value) where T : class
    {
        try
        {
            return string.IsNullOrEmpty(value) ? null : JsonSerializer.Deserialize<T>(protector.Unprotect(value));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private sealed record SealedRequest(string Query, DateTimeOffset ExpiresAt);

    private sealed record SealedAnswer(string Query, Guid ProfileId, bool Approved, DateTimeOffset ExpiresAt);
}

/// <param name="Query">The app's request, as <see cref="ConnectRequests.QueryOf"/> gives it.</param>
public sealed record ConnectRequest(string Query, ConnectedApp App, string RedirectUri);

public sealed record ConnectAnswer(ProfileId ProfileId, bool Approved);
