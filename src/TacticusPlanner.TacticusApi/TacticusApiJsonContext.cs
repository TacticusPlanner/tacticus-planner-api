using System.Text.Json;
using System.Text.Json.Serialization;
using TacticusPlanner.TacticusApi.Models.Guild;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using TacticusPlanner.TacticusApi.Models.Player;

namespace TacticusPlanner.TacticusApi;

/// <summary>
/// Source-generated JSON metadata for the Tacticus API responses. Refit 17 no longer falls back to
/// reflection-based JSON, so every response type <see cref="ITacticusApi"/> returns must be listed here.
/// Web defaults (camelCase, case-insensitive) plus string enums, because the Tacticus API serializes
/// enums (rarity, encounterType, damageType) as strings.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PlayerResponse))]
[JsonSerializable(typeof(GuildResponse))]
[JsonSerializable(typeof(GuildRaidResponse))]
internal sealed partial class TacticusApiJsonContext : JsonSerializerContext;
