using System.Security.Cryptography;
using System.Text;
using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;
using Vogen;

namespace TacticusPlanner.Domain.ConnectedApps;

[ValueObject<Guid>]
public readonly partial struct AppConnectionId : IGuidValueObject;

/// <summary>An AI app the player let read their planner data (<c>connected-apps</c>): one per approval, so the same app
/// can have several. Deleting it ends the app's access.</summary>
public class AppConnection : BaseEntity<AppConnectionId>
{
    public const int KeyHashLength = 32;

    /// <summary>A connection ends when the app has not used it for this long.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public ProfileId ProfileId { get; init; }

    /// <summary>The app's id in the API's list of apps.</summary>
    public string AppId { get; init; } = string.Empty;

    /// <summary>SHA-256 of the random key the app presents, so the stored row cannot be used as one.</summary>
    public byte[] KeyHash { get; init; } = [];

    /// <summary>Written at most once an hour.</summary>
    public DateTimeOffset LastUsedAt { get; set; }

    public static byte[] HashKey(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
