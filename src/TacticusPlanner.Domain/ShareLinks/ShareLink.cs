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
    /// same link again.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>Lowercase hex SHA-256 of <see cref="Token"/>; links are found by it.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public virtual Profile? Profile { get; set; }
}
