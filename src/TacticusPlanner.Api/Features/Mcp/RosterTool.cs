using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using TacticusPlanner.Domain.PlayerData.Chunks;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;
using TacticusPlanner.GameDomain;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Mcp;

/// <param name="SyncedAt">When the player last synced from the game.</param>
/// <param name="Total">Number of units returned.</param>
/// <param name="Units">From the most to the least progressed.</param>
public sealed record McpRoster(DateTimeOffset SyncedAt, int Total, IReadOnlyList<McpUnit> Units);

/// <param name="Rank">Null for a machine of war, which has none.</param>
/// <param name="Abilities">Level by kind: active and passive, or primary and secondary for a machine of war.</param>
public sealed record McpUnit(
    string Name,
    string Type,
    string? Faction,
    string? Alliance,
    string Rarity,
    string Stars,
    int Level,
    string? Rank,
    IReadOnlyDictionary<string, int> Abilities,
    long Shards,
    long MythicShards);

[McpServerToolType]
public sealed class RosterTool(PlannerDbContext db, IGameCatalogProvider catalogProvider)
{
    private const string Character = "character";
    private const string MachineOfWar = "machineOfWar";

    // The names (not localized) are for the model: it has no other way to know what an id means.
    [McpServerTool(Name = "get_roster", Title = "Get roster", ReadOnly = true, OpenWorld = false)]
    [Description(
        "Lists the characters and machines of war the player owns, with rarity, stars, rank, level, ability levels and "
        + "spare shards, from the most to the least progressed. Ranks go Stone, Iron, Bronze, Silver, Gold, Diamond, "
        + "Adamantine, each from 1 to 3. Use the filters when the question is about a part of the roster.")]
    public async Task<McpRoster> GetRosterAsync(
        [Description("Part of a unit's name.")] string? name = null,
        [Description("character or machineOfWar.")] string? type = null,
        [Description("Faction, for example Ultramarines.")] string? faction = null,
        [Description("Imperial, Chaos or Xenos.")] string? alliance = null,
        [Description("Common, Uncommon, Rare, Epic, Legendary or Mythic.")] string? rarity = null,
        [Description("Only characters at this rank or above, for example Gold1.")] string? minRank = null,
        CancellationToken ct = default)
    {
        var catalog = catalogProvider.Current;
        type = Accepted("type", type, [Character, MachineOfWar]);
        faction = Accepted("faction", faction, catalog.Views.FactionViews.Select(item => item.Id));
        alliance = Accepted("alliance", alliance, catalog.Views.FactionViews.Select(item => item.Alliance).Distinct());
        rarity = Accepted("rarity", rarity, Enum.GetValues<UnitProgression>().Select(ProgressionRules.RarityFor).Distinct());
        minRank = Accepted("minRank", minRank, Enum.GetNames<UnitRank>());
        var lowestRank = minRank is null ? (UnitRank?)null : Enum.Parse<UnitRank>(minRank);

        // Scoped to the connected player by PlannerDbContext's global query filter.
        var stored = await db.PlayerDataSnapshots.AsNoTracking()
            .Select(snapshot => new { snapshot.SyncedAt, snapshot.Characters, snapshot.Mows })
            .FirstOrDefaultAsync(ct)
            ?? throw new McpException("No game data yet. Ask the player to sync in Tacticus Planner first.");

        var characters = catalog.CharacterViews.ToDictionary(item => item.Id);
        var mows = catalog.MowList.ToDictionary(item => item.Id);
        var units = stored.Characters
            .Where(unit => lowestRank is null || unit.Rank >= lowestRank)
            .OrderByDescending(unit => unit.Rank).ThenByDescending(unit => unit.ProgressionIndex).ThenByDescending(unit => unit.XpLevel)
            .Select(unit => characters.GetValueOrDefault(unit.UnitId.Value) is { } known
                ? ToUnit(unit, Character, unit.Rank, known.Name, known.Faction, known.Alliance, known.Abilities)
                : ToUnit(unit, Character, unit.Rank, unit.UnitId.Value, null, null, []))
            .Concat(stored.Mows
                .Where(_ => lowestRank is null)
                .OrderByDescending(unit => unit.ProgressionIndex).ThenByDescending(unit => unit.Abilities.Sum(ability => ability.Level))
                .Select(unit => mows.GetValueOrDefault(unit.UnitId.Value) is { } known
                    ? ToUnit(unit, MachineOfWar, null, known.Name, known.Faction, known.Alliance, known.Abilities)
                    : ToUnit(unit, MachineOfWar, null, unit.UnitId.Value, null, null, [])))
            .Where(unit => (name is null || unit.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                && (type is null || unit.Type == type)
                && (faction is null || unit.Faction == faction)
                && (alliance is null || unit.Alliance == alliance)
                && (rarity is null || unit.Rarity == rarity))
            .ToList();

        return new McpRoster(stored.SyncedAt, units.Count, units);
    }

    private static McpUnit ToUnit(
        PlayerBaseUnitRecord unit,
        string type,
        UnitRank? rank,
        string name,
        string? faction,
        string? alliance,
        IReadOnlyList<GameCatalogUnitAbility> abilities) => new(
            name,
            type,
            faction,
            alliance,
            ProgressionRules.RarityFor(unit.ProgressionIndex),
            ProgressionRules.WireName(unit.ProgressionIndex).Split(':')[1],
            unit.XpLevel,
            rank?.ToString(),
            unit.Abilities
                .Join(abilities, own => own.AbilityId, known => known.Id, (own, known) => (known.Kind, own.Level))
                .ToDictionary(ability => ability.Kind, ability => ability.Level),
            unit.Shards,
            unit.MythicShards);

    /// <summary>The accepted value written as the game writes it, or null for no filter. A wrong one is told the right
    /// ones, so the app can correct itself.</summary>
    private static string? Accepted(string filter, string? value, IEnumerable<string> accepted) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : accepted.FirstOrDefault(item => item.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new McpException($"Unknown {filter} '{value}'. Use one of: {string.Join(", ", accepted)}.");
}
