using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Features.ConnectedApps;

/// <summary>What the player approved. The code the browser takes to the app is this record, sealed.</summary>
/// <param name="ConnectionId">The id the connection will get, so a code can make only one.</param>
public sealed record ConnectCode(
    Guid ConnectionId, Guid ProfileId, string ClientId, string RedirectUri, string CodeChallenge, DateTimeOffset ExpiresAt);

/// <summary>Seals codes with the Data Protection keys the replicas share, so an unused one leaves nothing behind.</summary>
public sealed class ConnectCodes(IDataProtectionProvider protection, TimeProvider time)
{
    /// <summary>The app collects its key at once.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    private readonly IDataProtector protector = protection.CreateProtector("connected-apps.code");

    public string Issue(ConnectRequest request, ProfileId profileId) => protector.Protect(JsonSerializer.Serialize(
        new ConnectCode(
            Guid.CreateVersion7(),
            profileId.Value,
            request.App.ClientId,
            request.RedirectUri,
            request.CodeChallenge,
            time.GetUtcNow() + Lifetime)));

    /// <summary>Null when the code is not ours, was altered or has expired.</summary>
    public ConnectCode? Open(string code)
    {
        try
        {
            var opened = JsonSerializer.Deserialize<ConnectCode>(protector.Unprotect(code));
            return opened?.ExpiresAt >= time.GetUtcNow() ? opened : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
