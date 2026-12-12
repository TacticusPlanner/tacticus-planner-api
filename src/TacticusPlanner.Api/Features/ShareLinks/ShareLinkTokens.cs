using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace TacticusPlanner.Api.Features.ShareLinks;

/// <summary>Share-link tokens (<c>share-links</c>): 16 random bytes as base64url without padding (22 characters),
/// found by the lowercase hex SHA-256 of the token.</summary>
public static class ShareLinkTokens
{
    public const int ByteLength = 16;

    /// <summary>The length of a token's base64url text.</summary>
    public const int Length = 22;

    public static string Mint() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(ByteLength));

    /// <summary>Whether <paramref name="token"/> has a minted token's shape, so a malformed one is answered without a
    /// database read.</summary>
    public static bool IsWellFormed(string? token) =>
        token is { Length: Length }
        && token.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
        && Base64Url.IsValid(token);

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
