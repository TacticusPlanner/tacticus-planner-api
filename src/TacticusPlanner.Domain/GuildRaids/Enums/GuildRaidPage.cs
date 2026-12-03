using System.Text.Json.Serialization;

namespace TacticusPlanner.Domain.GuildRaids.Enums;

/// <summary>A Guild Raid page a role group can land on. Every handout page is listed, built or not; the client picks
/// a fallback for one it lacks.</summary>
/// <remarks>Stored in <see cref="GuildRaidSettings"/> by the names below: renaming one needs a data migration.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<GuildRaidPage>))]
public enum GuildRaidPage
{
    [JsonStringEnumMemberName("overview")]
    Overview,

    [JsonStringEnumMemberName("yourOverview")]
    YourOverview,

    [JsonStringEnumMemberName("damage")]
    Damage,

    [JsonStringEnumMemberName("leaderboard")]
    Leaderboard,

    [JsonStringEnumMemberName("loops")]
    Loops,

    [JsonStringEnumMemberName("performance")]
    Performance,

    [JsonStringEnumMemberName("history")]
    History,

    [JsonStringEnumMemberName("tokens")]
    Tokens,

    [JsonStringEnumMemberName("readiness")]
    Readiness,
}
