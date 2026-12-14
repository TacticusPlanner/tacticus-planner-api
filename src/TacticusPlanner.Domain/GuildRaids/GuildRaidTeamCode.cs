using System.Globalization;
using System.Text.RegularExpressions;
using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// A hit's units as one short text, for a summary row's best hit: one entry per unit, heroes then the Machine of War,
/// each by position, joined with <c>,</c>. An entry is the kind (<c>h</c> hero, <c>m</c> Machine of War) and position,
/// the power, then the unit id, joined with <c>:</c>; for example <c>h0:12000:ultraTitus,m0:5000:ultraLandRaider</c>.
/// About a third of the same units as JSON objects. Empty for a hit with no units. A unit id's <c>,</c> and <c>%</c>
/// are written <c>%2C</c> and <c>%25</c>, so every id Tacticus may send reads back: the hits it came from are deleted.
/// </summary>
public static partial class GuildRaidTeamCode
{
    public static string Encode(IEnumerable<GuildRaidAttackUnit> units) =>
        string.Join(',', units.OrderBy(unit => unit.Kind).ThenBy(unit => unit.Position)
            .Select(unit => string.Create(
                CultureInfo.InvariantCulture,
                $"{(unit.Kind == GuildRaidAttackUnitKind.Hero ? 'h' : 'm')}{unit.Position}:{unit.Power}:{Escape(unit.UnitId)}")));

    public static List<GuildRaidAttackUnit> Decode(string code) =>
        code.Length == 0
            ? []
            : [.. code.Split(',').Select(entry =>
            {
                var parts = entry.Split(':', 3);
                return new GuildRaidAttackUnit
                {
                    Kind = parts[0][0] == 'h' ? GuildRaidAttackUnitKind.Hero : GuildRaidAttackUnitKind.MachineOfWar,
                    Position = int.Parse(parts[0].AsSpan(1), CultureInfo.InvariantCulture),
                    Power = int.Parse(parts[1], CultureInfo.InvariantCulture),
                    UnitId = Unescape(parts[2]),
                };
            })];

    private static string Escape(string unitId) =>
        unitId.Replace("%", "%25", StringComparison.Ordinal).Replace(",", "%2C", StringComparison.Ordinal);

    // One pass, so an escaped "%" is never read as the start of another escape.
    private static string Unescape(string unitId) =>
        Escapes().Replace(unitId, match => match.Groups[1].Value == "25" ? "%" : ",");

    [GeneratedRegex("%(25|2C)")]
    private static partial Regex Escapes();
}
