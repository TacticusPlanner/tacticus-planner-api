using TacticusPlanner.Domain.ShareLinks;

namespace TacticusPlanner.Api.Features.ShareLinks;

/// <summary>The route segment of each <see cref="ShareLinkKind"/> in <c>me/share-links/{kind}</c>. A new kind adds
/// its segment here, its precondition in <see cref="ShareLinkService"/> and its own public read endpoint.</summary>
public static class ShareLinkKinds
{
    private static readonly Dictionary<string, ShareLinkKind> BySegment = new(StringComparer.Ordinal)
    {
        ["roster"] = ShareLinkKind.Roster,
    };

    /// <summary>The kind named by a route segment, or null for an unknown one (answered as 404).</summary>
    public static ShareLinkKind? FromSegment(string? segment) =>
        segment is not null && BySegment.TryGetValue(segment, out var kind) ? kind : null;
}
