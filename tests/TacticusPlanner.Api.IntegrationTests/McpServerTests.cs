using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.PlayerData.Chunks;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameDomain;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>What connected apps can call (<c>mcp-server</c>).</summary>
public sealed class McpServerTests : IAsyncDisposable
{
    private readonly ConnectedAppsApi api = new(("RateLimiting:McpPerMinute", "20"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => api.DisposeAsync();

    [Fact]
    public async Task WithoutAKeyTheAnswerLeadsToTheMetadata()
    {
        var response = await api.CallAsync(token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        const string metadataUrl = "https://api.example/.well-known/oauth-protected-resource/mcp";
        Assert.Contains($"resource_metadata=\"{metadataUrl}\"", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        using var metadata = JsonDocument.Parse(await api.App.GetStringAsync(metadataUrl, Ct));
        Assert.Equal(ConnectedAppsApi.Mcp, metadata.RootElement.GetProperty("resource").GetString());
        Assert.Equal("https://api.example/", metadata.RootElement.GetProperty("authorization_servers")[0].GetString());
    }

    [Fact]
    public async Task KeysWorkOnlyWhereTheyBelong()
    {
        var (browser, _) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);

        // The browser's session and the identity provider's token.
        Assert.Equal(HttpStatusCode.Unauthorized, (await ConnectedAppsApi.CallAsync(browser, null, "tools/list")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CallAsync(api.SignIn.AccessToken())).StatusCode);

        var elsewhere = api.SignIn.Browser(sendHeader: false);
        elsewhere.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await elsewhere.GetAsync("/api/v1/account", Ct)).StatusCode);

        // Clients open a GET stream and go on without one when told so; a 401 would make them start over.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await elsewhere.GetAsync("/mcp", Ct)).StatusCode);
    }

    [Fact]
    public async Task ARunawayAppIsSlowedDownAlone()
    {
        var (browser, _) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);
        var (otherBrowser, _) = await api.PlayerAsync();
        var other = await api.ConnectAsync(otherBrowser);

        for (var call = 0; call < 20; call++)
        {
            Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(key)).StatusCode);
        }

        var limited = await api.CallAsync(key);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.InRange(limited.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        Assert.Equal(HttpStatusCode.OK, (await api.CallAsync(other)).StatusCode);
    }

    [Fact]
    public async Task EachPlayersAppReadsItsOwnRoster()
    {
        var (browser, profileId) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);
        var (otherBrowser, _) = await api.PlayerAsync();
        var other = await api.ConnectAsync(otherBrowser);
        await SeedRosterAsync(profileId);

        var tools = await (await api.CallAsync(key)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"get_roster\"", tools, StringComparison.Ordinal);
        Assert.Contains("\"readOnlyHint\":true", tools, StringComparison.Ordinal);

        var (isError, text) = await api.CallToolAsync(key, "get_roster");
        Assert.False(isError, text);
        using var roster = JsonDocument.Parse(text);
        Assert.Equal(4, roster.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(
            """
            {"name":"Bellator","type":"character","faction":"Ultramarines","alliance":"Imperial","rarity":"Legendary","stars":"RedThreeStars","level":40,"rank":"Gold2","abilities":{"active":30,"passive":25},"shards":12,"mythicShards":0}
            """,
            roster.RootElement.GetProperty("units")[0].GetRawText());

        var (nothingSynced, message) = await api.CallToolAsync(other, "get_roster");
        Assert.True(nothingSynced);
        Assert.Contains("sync in Tacticus Planner first", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRosterCanBeNarrowed()
    {
        var (browser, profileId) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);
        await SeedRosterAsync(profileId);

        Assert.Equal("Bellator,Kharn,newUnit,Biovore", await NamesAsync(new { }));
        Assert.Equal("Bellator", await NamesAsync(new { name = "bell" }));
        Assert.Equal("Biovore", await NamesAsync(new { type = "machineOfWar" }));
        Assert.Equal("Biovore", await NamesAsync(new { alliance = "Xenos" }));
        Assert.Equal("Kharn", await NamesAsync(new { rarity = "Rare" }));
        Assert.Equal("Bellator", await NamesAsync(new { minRank = "Gold1" }));
        Assert.Equal("Bellator", await NamesAsync(new { faction = "ultramarines", minRank = "Gold1" }));
        Assert.Equal("", await NamesAsync(new { faction = "Tyranids", type = "character" }));

        async Task<string> NamesAsync(object filters)
        {
            var (isError, text) = await api.CallToolAsync(key, "get_roster", filters);
            Assert.False(isError, text);
            using var roster = JsonDocument.Parse(text);
            return string.Join(',', roster.RootElement.GetProperty("units").EnumerateArray()
                .Select(unit => unit.GetProperty("name").GetString()));
        }
    }

    [Fact]
    public async Task AWrongFilterIsToldTheRightValues()
    {
        var (browser, _) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser);

        var (isError, message) = await api.CallToolAsync(key, "get_roster", new { minRank = "Platinum1" });

        Assert.True(isError);
        Assert.Contains("Unknown minRank 'Platinum1'. Use one of: Stone1, Stone2,", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolCallsAreReported()
    {
        var (browser, profileId) = await api.PlayerAsync();
        var key = await api.ConnectAsync(browser, ConnectedAppsApi.ClaudeCode);

        await api.CallToolAsync(key, "get_roster");
        await SeedRosterAsync(profileId);
        await api.CallToolAsync(key, "get_roster");
        await api.CallToolAsync(key, "get_roster", new { minRank = "Platinum1" });
        await api.CallToolAsync(key, "get_roster", new { name = new { not = "text" } });
        await ConnectedAppsApi.CallAsync(api.App, key, "tools/call", new { name = "no_such_tool", arguments = new { } });
        await api.CallAsync(key);

        Assert.Equal(
            new[] { AiAppToolOutcome.Refused, AiAppToolOutcome.Ok, AiAppToolOutcome.Refused, AiAppToolOutcome.Failed }
                .Select(outcome => new AiAppToolCalled(AiApp.ClaudeCode, AiAppTool.GetRoster, outcome)),
            await api.ReportedAsync<AiAppToolCalled>(browser));
    }

    private Task<int> SeedRosterAsync(ProfileId profileId) => api.SignIn.WithDbAsync(async db =>
    {
        db.PlayerDataSnapshots.Add(new PlayerDataSnapshot
        {
            Id = profileId,
            SyncedAt = DateTimeOffset.UnixEpoch,
            Characters =
            [
                new PlayerCharacterRecord
                {
                    UnitId = UnitId.From("newUnit"), Rank = UnitRank.Stone1, ProgressionIndex = UnitProgression.CommonNone,
                },
                new PlayerCharacterRecord
                {
                    UnitId = UnitId.From("ultraInceptorSgt"), Rank = UnitRank.Gold2,
                    ProgressionIndex = UnitProgression.LegendaryRedThreeStars, XpLevel = 40, Shards = 12,
                    Abilities =
                    [
                        new PlayerUnitAbilityRecord { AbilityId = "DeathFromAbove", Level = 30 },
                        new PlayerUnitAbilityRecord { AbilityId = "ShockAssault", Level = 25 },
                    ],
                },
                new PlayerCharacterRecord
                {
                    UnitId = UnitId.From("worldKharn"), Rank = UnitRank.Silver1, ProgressionIndex = UnitProgression.RareRedOneStar,
                },
            ],
            Mows =
            [
                new PlayerMowRecord { UnitId = UnitId.From("tyranBiovore"), ProgressionIndex = UnitProgression.EpicRedOneStar },
            ],
        });
        return await db.SaveChangesAsync(Ct);
    });
}
