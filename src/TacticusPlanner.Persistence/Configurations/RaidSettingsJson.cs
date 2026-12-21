using System.Text.Json;
using System.Text.Json.Serialization;
using TacticusPlanner.Domain.GuildRaids;

namespace TacticusPlanner.Persistence.Configurations;

/// <summary>How <see cref="GuildRaidSettings"/> is written to <c>guilds.raid_settings</c>: camelCase properties, enums
/// and role keys by name.</summary>
internal static class RaidSettingsJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    public static string? Serialize(GuildRaidSettings? settings) =>
        settings == null ? null : JsonSerializer.Serialize(settings, Options);
}
