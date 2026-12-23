using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>Which served <c>guild-raid-meta</c> comp a lineup fields (spec: guild-raid-readiness, "Rows list the raid
/// comps a player has used").</summary>
public static class GuildRaidCompMatcher
{
    /// <summary>
    /// The comp whose signature is among <paramref name="heroes"/> and that has the most of its own heroes (signature
    /// and core, once each) there; the earlier one in the catalog on a tie, null without a signature.
    /// </summary>
    public static string? Match(IReadOnlySet<string> heroes, IReadOnlyList<GameCatalogGuildRaidMetaCompView> comps) =>
        // MaxBy keeps the first of equals, which is the catalog's order.
        comps.Where(comp => heroes.Contains(comp.SignatureUnitId))
            .MaxBy(comp => comp.CoreCharacterIds.Append(comp.SignatureUnitId).Distinct(StringComparer.Ordinal).Count(heroes.Contains))
            ?.Id;

    /// <summary>The comps <paramref name="lineups"/> field, each once, in the catalog's order.</summary>
    public static IReadOnlyList<string> CompIds(
        IEnumerable<IReadOnlySet<string>> lineups, IReadOnlyList<GameCatalogGuildRaidMetaCompView> comps)
    {
        var fielded = lineups.Select(heroes => Match(heroes, comps)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. comps.Select(comp => comp.Id).Where(fielded.Contains)];
    }
}
