using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Refit;
using TacticusPlanner.TacticusApi;
using TacticusPlanner.TacticusApi.Models.Guild;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using TacticusPlanner.TacticusApi.Models.Shared;

namespace TacticusPlanner.Api.Tests;

public class TacticusApiRegistrationTests
{
    // Refit 16 has no reflection request builder by default; a non-generated registration only fails when the
    // client is first resolved, so this guards against a runtime-only 500.
    [Fact]
    public void TacticusApiClientResolvesWithoutReflectionBuilder()
    {
        using var provider = new ServiceCollection().AddTacticusApi("https://example.test").BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<ITacticusApi>());
    }

    // Refit 17 has no reflection-based JSON by default, so a response type missing from the source-generated
    // context only fails when a real response is deserialized. These run each endpoint end to end.
    [Fact]
    public async Task PlayerResponseDeserializes()
    {
        var api = CreateClient("""
            {
              "player": {
                "details": { "name": "Tester", "powerLevel": 1234 },
                "units": [{ "id": "ultraCalgar", "name": "Calgar", "rank": 5, "shards": 10 }],
                "inventory": { "requisitionOrders": { "regular": 3, "blessed": 1 } },
                "progress": {}
              },
              "metaData": { "configHash": "abc", "lastUpdatedOn": 1700000000, "scopes": ["Player"] }
            }
            """);

        var response = await api.GetPlayerAsync("key", TestContext.Current.CancellationToken);

        Assert.Equal("Tester", response.Player.Details.Name);
        Assert.Equal("ultraCalgar", Assert.Single(response.Player.Units).Id);
        Assert.Equal(3, response.Player.Inventory.RequisitionOrders?.Regular);
    }

    [Fact]
    public async Task GuildResponseDeserializesStringEnums()
    {
        var api = CreateClient("""
            {
              "guild": {
                "guildId": "6f1c5a5e-6f0b-4c5d-9d5e-0f6f3c1c2b11",
                "guildTag": "TAG",
                "name": "Guild",
                "level": 40,
                "members": [{ "userId": "1b4e28ba-2fa1-11d2-883f-0016d3cca427", "role": "CO_LEADER", "level": 50 }],
                "guildRaidSeasons": [80, 81]
              }
            }
            """);

        var response = await api.GetGuildAsync("key", TestContext.Current.CancellationToken);

        Assert.Equal(GuildRole.CO_LEADER, Assert.Single(response.Guild.Members).Role);
        Assert.Equal([80, 81], response.Guild.GuildRaidSeasons);
    }

    [Fact]
    public async Task GuildRaidResponseDeserializesStringEnums()
    {
        var api = CreateClient("""
            {
              "season": 81,
              "seasonConfigId": "season81",
              "entries": [{
                "userId": "1b4e28ba-2fa1-11d2-883f-0016d3cca427",
                "tier": 4,
                "encounterType": "SideBoss",
                "unitId": "Boss",
                "rarity": "Legendary",
                "damageDealt": 12345,
                "damageType": "Bomb",
                "heroDetails": [],
                "machineOfWarDetails": null
              }]
            }
            """);

        var response = await api.GetGuildRaidBySeasonAsync("key", 81, TestContext.Current.CancellationToken);

        var entry = Assert.Single(response.Entries);
        Assert.Equal(EncounterType.SideBoss, entry.EncounterType);
        Assert.Equal(Rarity.Legendary, entry.Rarity);
        Assert.Equal(DamageType.Bomb, entry.DamageType);
    }

    private static ITacticusApi CreateClient(string json)
    {
        var services = new ServiceCollection().AddTacticusApi("https://example.test");
        services.AddHttpClient(UniqueName.ForType<ITacticusApi>()).ConfigurePrimaryHttpMessageHandler(() => new StubHandler(json));
        var provider = services.BuildServiceProvider();

        return provider.GetRequiredService<ITacticusApi>();
    }

    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
    }
}
