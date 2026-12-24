using System.Text.Json.Serialization;

namespace TacticusPlanner.Domain.UserSettings;

/// <summary>What a raid farms: an upgrade material by its rarity, or character shards. Stored by name.</summary>
public enum RaidMaterial
{
    Common,
    Uncommon,
    Rare,
    Epic,
    Legendary,
    Mythic,
    Shard,
}

/// <summary>The kinds of campaign battle the raid location matrix tells apart. Stored by name.</summary>
public enum RaidCampaignType
{
    Elite,

    /// <summary>A campaign event's Extremis track.</summary>
    Extremis,

    /// <summary>A campaign event's Standard track.</summary>
    Standard,
    Mirror,
    Normal,

    /// <summary>The first Indomitus battles, which cost less energy.</summary>
    Early,
}

/// <summary>One cell of the raid location matrix: <paramref name="Material"/> farmed in
/// <paramref name="CampaignType"/> battles.</summary>
public readonly record struct RaidLocation(
    [property: JsonRequired] RaidMaterial Material,
    [property: JsonRequired] RaidCampaignType CampaignType)
{
    /// <summary>The stored form, such as <c>Epic:Mirror</c>.</summary>
    public string ToStored() => $"{Material}:{CampaignType}";

    /// <summary>The cell a stored value names, or null when it names none this version knows.</summary>
    public static RaidLocation? FromStored(string stored) =>
        stored.Split(':') is [var material, var campaignType]
        && Enum.TryParse<RaidMaterial>(material, out var parsedMaterial) && Enum.IsDefined(parsedMaterial)
        && Enum.TryParse<RaidCampaignType>(campaignType, out var parsedType) && Enum.IsDefined(parsedType)
            ? new RaidLocation(parsedMaterial, parsedType)
            : null;
}
