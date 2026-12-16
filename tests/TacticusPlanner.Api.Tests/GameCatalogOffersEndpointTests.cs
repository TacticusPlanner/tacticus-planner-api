using System.Net;
using System.Text.Json.Nodes;

namespace TacticusPlanner.Api.Tests;

public sealed class GameCatalogOffersEndpointTests(GameCatalogApiFactory factory) : IClassFixture<GameCatalogApiFactory>
{
    [Fact]
    public async Task ServesEveryOfferSignedOutWithItsPricedRewards()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/game-catalog/offers");
        request.Headers.Add(TestAuthenticationHandler.NoAuthHeader, "1");

        var response = await factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var envelope = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        var offers = envelope["data"]!.AsArray();
        // The prices themselves are game data (covered in GameCatalog.Tests); this checks the served shape.
        Assert.NotEmpty(offers);
        var offer = offers.First(node => node!["rewards"]!.AsArray().Count > 0)!;
        Assert.False(string.IsNullOrEmpty(offer["id"]!.GetValue<string>()));
        Assert.False(string.IsNullOrEmpty(offer["category"]!.GetValue<string>()));
        Assert.True(offer["priceUsdCents"]!.GetValue<int>() >= 0);
        Assert.True(offer["valueBs"]!.GetValue<double>() >= 0);
        var reward = offer["rewards"]![0]!;
        Assert.False(string.IsNullOrEmpty(reward["type"]!.GetValue<string>()));
        Assert.False(string.IsNullOrEmpty(reward["basis"]!.GetValue<string>()));
        Assert.True(reward["min"]!.GetValue<int>() <= reward["max"]!.GetValue<int>());
        Assert.Contains(offers, node => node!["eventKind"]?.GetValue<string>() == "heroReleaseEvent" && node["eventWeek"] is not null);
        // Offers not sold for real money carry their cost; a real-money offer has none.
        var shop = offers.First(node => node!["cost"] is JsonObject)!;
        Assert.False(string.IsNullOrEmpty(shop["cost"]!["type"]!.GetValue<string>()));
        Assert.True(shop["cost"]!["amount"]!.GetValue<int>() >= 0);
        Assert.Contains(offers, node => node!["cost"] is null && node["priceUsdCents"]!.GetValue<int>() > 0);
    }
}
