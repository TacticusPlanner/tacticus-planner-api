using System.ComponentModel.DataAnnotations;

namespace TacticusPlanner.Api.Features.ShareLinks;

public sealed class ShareLinkOptions
{
    public const string SectionName = "ShareLinks";

    /// <summary>Public share reads allowed per client per minute, counted per API replica. A client is an IPv4
    /// address or an IPv6 /64 prefix.</summary>
    [Range(1, 100_000)]
    public int PublicReadsPerMinute { get; set; } = 60;
}
