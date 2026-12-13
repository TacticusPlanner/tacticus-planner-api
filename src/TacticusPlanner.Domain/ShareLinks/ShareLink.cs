using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;
using Vogen;

namespace TacticusPlanner.Domain.ShareLinks;

[ValueObject<Guid>]
public readonly partial struct ShareLinkId : IGuidValueObject;

/// <summary>What a share link shows. Stored as its C# name; each kind has its own public read endpoint and
/// payload, while the token, storage and owner endpoints are shared (<c>share-links</c>).</summary>
public enum ShareLinkKind
{
    /// <summary>The owner's live synced roster (characters and MoWs).</summary>
    Roster,
}

/// <summary>
/// A read-only link to one kind of the profile's data (<c>share-links</c>). At most one per profile and kind.
/// Anyone with <see cref="Token"/> can read what the kind shares, without signing in, until the owner replaces
/// the token or deletes the link.
/// </summary>
public class ShareLink : BaseEntity<ShareLinkId>
{
    public ProfileId ProfileId { get; set; }

    public ShareLinkKind Kind { get; set; }

    /// <summary>The token in the link, encrypted at rest (<c>share_links.token</c>), kept so the owner can copy the
    /// same link again. Set only by <see cref="Issue"/>, together with its hash.</summary>
    public string Token { get; private set; } = string.Empty;

    /// <summary>The hash of <see cref="Token"/>; links are found by it. Always <see cref="ShareLinkTokenHash.Of"/>
    /// of the token.</summary>
    public ShareLinkTokenHash TokenHash { get; private set; }

    /// <summary>When the current token was issued (UTC). A new token is a new link to whoever holds the old one, so
    /// this moves on every <see cref="Issue"/>, while <c>CreatedAt</c> stays the row's creation time.</summary>
    public DateTimeOffset IssuedAt { get; private set; }

    /// <summary>Gives the link <paramref name="token"/>: sets the token, its hash and the issue time together, so the
    /// hash can never disagree with the token. The previous token stops resolving once this is saved.</summary>
    public void Issue(string token, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        Token = token;
        TokenHash = ShareLinkTokenHash.Of(token);
        IssuedAt = now;
    }

    public virtual Profile? Profile { get; set; }
}
