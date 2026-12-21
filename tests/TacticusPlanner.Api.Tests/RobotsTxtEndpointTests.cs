using System.Net;
using TacticusPlanner.Api.Http;

namespace TacticusPlanner.Api.Tests;

public sealed class RobotsTxtEndpointTests(GameCatalogApiFactory factory) : IClassFixture<GameCatalogApiFactory>
{
    [Fact]
    public async Task RobotsTxtAllowsOnlyTheDataPagesRenderWith()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = factory.CreateClient();

        using var response = await client.GetAsync(RobotsTxt.Path, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            "User-agent: *\nAllow: /api/v1/game-catalog/\nAllow: /api/v1/feature-flags\nDisallow: /\n",
            await response.Content.ReadAsStringAsync(ct));
    }
}
