using System.Text.Json;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Where Guild Raid seasons fall in time, from the catalog's <c>guild-raid-season</c> definition (spec:
/// guild-raid-performance, "Seasons carry their dates"). Upstream sends no dates, so they are projected from the
/// definition's anchor and fixed cadence, for any season number. Nothing is stored.
/// </summary>
/// <param name="Anchor">When <paramref name="SeasonAtAnchor"/> starts.</param>
/// <param name="IntervalDays">Days from one season's start to the next: the days of tokens a season gets, since tokens
/// keep regenerating on the break day and are spent in the next season.</param>
/// <param name="DurationDays">The play days: attacks can be made from the start to the end.</param>
public sealed record GuildRaidSeasonCalendar(DateTimeOffset Anchor, int SeasonAtAnchor, int IntervalDays, int DurationDays)
{
    public const string DefinitionId = "guild-raid-season";

    /// <summary>The days of tokens a season gets.</summary>
    public int TokenDays => IntervalDays;

    public DateTimeOffset StartsAt(int season) => Anchor.AddDays((double)(season - SeasonAtAnchor) * IntervalDays);

    public DateTimeOffset EndsAt(int season) => StartsAt(season).AddDays(DurationDays);

    /// <summary>The calendar, or null when the catalog cannot place seasons: no such definition, a recurrence that is not
    /// <c>Fixed</c>, or a missing anchor, interval, duration or <c>seasonNumberAtAnchor</c>.</summary>
    public static GuildRaidSeasonCalendar? From(IEnumerable<GameCatalogEventDefinition> definitions)
    {
        var definition = definitions.FirstOrDefault(item => item.Id == DefinitionId);
        if (definition is not { Recurrence: { Kind: "Fixed", AnchorUtc: { } anchor, IntervalDays: > 0 and var interval, DurationDays: > 0 and var duration } }
            || definition.Config is not { ValueKind: JsonValueKind.Object } config
            || !config.TryGetProperty("seasonNumberAtAnchor", out var number)
            || number.ValueKind != JsonValueKind.Number
            || !number.TryGetInt32(out var seasonAtAnchor))
        {
            return null;
        }

        return new GuildRaidSeasonCalendar(anchor, seasonAtAnchor, interval, duration);
    }

    public static GuildRaidSeasonCalendar? From(IGameCatalogProvider catalog) => From(catalog.Current.EventDefinitions);
}
