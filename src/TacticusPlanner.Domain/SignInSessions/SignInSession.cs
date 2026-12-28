using System.Security.Cryptography;
using System.Text;
using TacticusPlanner.Domain.Common;

namespace TacticusPlanner.Domain.SignInSessions;

/// <summary>
/// One signed-in browser (<c>sign-in-sessions</c>). Keyed by the caller's issuer and subject rather than by profile:
/// a session exists from the first sign-in, before the first <c>GET account</c> provisions the profile.
/// </summary>
public class SignInSession : BaseEntity
{
    public const int KeyHashLength = 32;

    /// <summary>SHA-256 of the random key in the browser's cookie, so the stored row cannot be used as a cookie.</summary>
    public byte[] KeyHash { get; init; } = [];

    public string Issuer { get; init; } = string.Empty;

    public string Subject { get; init; } = string.Empty;

    /// <summary>The serialized authentication ticket (base64), encrypted at rest (<c>sign_in_sessions.ticket</c>).</summary>
    public string Ticket { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    public static byte[] HashKey(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
