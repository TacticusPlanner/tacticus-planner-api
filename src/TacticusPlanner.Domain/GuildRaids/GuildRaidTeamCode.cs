using System.Globalization;
using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// A hit's units as one short text, for a summary row's best hit: one entry per unit, heroes then the Machine of War,
/// each by position, joined with <c>,</c>. An entry is the kind (<c>h</c> hero, <c>m</c> Machine of War) and position,
/// the power, then the unit id, joined with <c>:</c>; for example <c>h0:12000:ultraTitus,m0:5000:ultraLandRaider</c>.
/// About a third of the same units as JSON objects. Empty for a hit with no units.
/// </summary>
public static class GuildRaidTeamCode
{
    public static string Encode(IEnumerable<GuildRaidAttackUnit> units) =>
        string.Join(',', units.OrderBy(unit => unit.Kind).ThenBy(unit => unit.Position)
            .Select(unit => string.Create(
                CultureInfo.InvariantCulture,
                $"{(unit.Kind == GuildRaidAttackUnitKind.Hero ? 'h' : 'm')}{unit.Position}:{unit.Power}:{unit.UnitId}")));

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
                    UnitId = parts[2],
                };
            })];
}
