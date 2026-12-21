using System.Net;
using System.Text.Json.Nodes;

namespace TacticusPlanner.Api.Tests;

public sealed class GameCatalogSurvivalEventsEndpointTests(GameCatalogApiFactory factory) : IClassFixture<GameCatalogApiFactory>
{
    [Fact]
    public async Task ServesEachSurvivalEventWithItsRulesAndDates()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/game-catalog/survival-events");
        request.Headers.Add(TestAuthenticationHandler.NoAuthHeader, "1");

        var response = await factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var envelope = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        var events = envelope["data"]!.AsArray();
        // The events themselves are game data (covered in GameCatalog.Tests); this checks the served shape.
        var ids = events.Select(node => node!["id"]!.GetValue<string>()).ToArray();
        Assert.NotEmpty(ids);
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        var dated = events.First(node => node!["startUtc"] is not null)!;
        Assert.True(DateTimeOffset.TryParse(dated["startUtc"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture, out _));
        Assert.True(dated["rules"]!["maxCharacters"]!.GetValue<int>() > 0);
        Assert.Contains(events, node => node!["featuredCharacterId"] is not null);
    }
}
