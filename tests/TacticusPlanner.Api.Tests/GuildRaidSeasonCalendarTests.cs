using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Tests;

public sealed class GuildRaidSeasonCalendarTests(GameCatalogApiFactory factory) : IClassFixture<GameCatalogApiFactory>
{
    private static readonly DateTimeOffset Anchor = new(2026, 10, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ShippedCatalogPlacesSeasonsFromTheAnchor()
    {
        var calendar = GuildRaidSeasonCalendar.From(factory.Services.GetRequiredService<IGameCatalogProvider>());

        Assert.NotNull(calendar);
        Assert.Equal(Anchor, calendar.StartsAt(112));
        Assert.Equal(14, calendar.TokenDays);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), calendar.StartsAt(115));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero), calendar.EndsAt(115));
        Assert.Equal(new DateTimeOffset(2026, 9, 23, 10, 0, 0, TimeSpan.Zero), calendar.StartsAt(110));
    }

    [Fact]
    public void MissingDefinitionPlacesNothing() =>
        Assert.Null(GuildRaidSeasonCalendar.From([Definition("guild-war-season")]));

    [Fact]
    public void NonFixedRecurrencePlacesNothing() =>
        Assert.Null(GuildRaidSeasonCalendar.From([Definition(kind: "None")]));

    [Fact]
    public void MissingSeasonNumberAtAnchorPlacesNothing() =>
        Assert.Null(GuildRaidSeasonCalendar.From([Definition(config: """{ "seasonLengthDays": 13 }""")]));

    [Fact]
    public void MissingAnchorPlacesNothing() =>
        Assert.Null(GuildRaidSeasonCalendar.From([Definition(anchor: null)]));

    private static GameCatalogEventDefinition Definition(
        string id = GuildRaidSeasonCalendar.DefinitionId,
        string kind = "Fixed",
        string config = """{ "seasonNumberAtAnchor": 112 }""") =>
        Definition(id, kind, config, Anchor);

    private static GameCatalogEventDefinition Definition(DateTimeOffset? anchor) =>
        Definition(GuildRaidSeasonCalendar.DefinitionId, "Fixed", """{ "seasonNumberAtAnchor": 112 }""", anchor);

    private static GameCatalogEventDefinition Definition(string id, string kind, string config, DateTimeOffset? anchor) =>
        new(id, "GuildRaidSeason", new GameCatalogEventRecurrence(kind, 14, 13, anchor), [],
            JsonDocument.Parse(config).RootElement.Clone());
}
