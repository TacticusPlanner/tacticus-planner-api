using System.ComponentModel.DataAnnotations;

namespace TacticusPlanner.Api.Features.ShareLinks;

public sealed class ShareLinkOptions
{
    public const string SectionName = "ShareLinks";

    /// <summary>Public share reads allowed per client IP per minute, counted per API replica.</summary>
    [Range(1, 100_000)]
    public int PublicReadsPerMinute { get; set; } = 60;
}
