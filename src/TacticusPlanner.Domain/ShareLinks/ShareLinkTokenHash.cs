using System.Security.Cryptography;
using System.Text;
using TacticusPlanner.Domain.Common;

namespace TacticusPlanner.Domain.ShareLinks;

/// <summary>
/// The 32-byte SHA-256 of a share-link token (<c>share-links</c>), stored as <c>bytea</c>; links are found by it.
/// Compares and hashes by content, like <see cref="Profiles.TacticusUserIdHash"/>.
/// </summary>
public readonly struct ShareLinkTokenHash : IEquatable<ShareLinkTokenHash>
{
    public const int Length = 32;

    private readonly byte[] value;

    private ShareLinkTokenHash(byte[] value) => this.value = value;

    /// <summary>The hash of <paramref name="token"/> (SHA-256 of its UTF-8 bytes). The one place a token is hashed,
    /// for both issuing and resolving a link.</summary>
    public static ShareLinkTokenHash Of(string token) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static ShareLinkTokenHash From(byte[] value)
    {
        if (value.Length != Length)
        {
            throw new ArgumentException($"A {nameof(ShareLinkTokenHash)} must be {Length} bytes.", nameof(value));
        }

        return new ShareLinkTokenHash((byte[])value.Clone());
    }

    public byte[] Value => (byte[])value.Clone();

    public bool Equals(ShareLinkTokenHash other) => KeyedHashEquality.Equals(value, other.value);

    public override bool Equals(object? obj) => obj is ShareLinkTokenHash other && Equals(other);

    public override int GetHashCode() => KeyedHashEquality.GetHashCode(value);

    public override string ToString() => Convert.ToHexStringLower(value);

    public static bool operator ==(ShareLinkTokenHash left, ShareLinkTokenHash right) => left.Equals(right);

    public static bool operator !=(ShareLinkTokenHash left, ShareLinkTokenHash right) => !left.Equals(right);
}
