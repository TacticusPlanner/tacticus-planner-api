using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.TacticusApi;

namespace TacticusPlanner.Api.Tests;

/// <summary>Runs the real Refit client registration against a canned HTTP response. The integration tests replace
/// <see cref="ITacticusApi"/> with a fake, so these are the only tests that exercise Refit's serialization.</summary>
public sealed class TacticusApiClientTests
{
    private const string PlayerJson = """
        {"player":{"details":{"name":"Probe","powerLevel":42},"units":[],"inventory":{"upgrades":[],"shards":[],"items":[]},"progress":{}},"metaData":{}}
        """;

    [Fact]
    public async Task PlayerResponseDeserializesThroughTheRegisteredClient()
    {
        var upstream = new CannedHandler(PlayerJson);
        var services = new ServiceCollection().AddTacticusApi("https://api.example.test");
        services.ConfigureAll<Microsoft.Extensions.Http.HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = upstream));
        using var provider = services.BuildServiceProvider();

        var response = await provider.GetRequiredService<ITacticusApi>()
            .GetPlayerAsync("token", TestContext.Current.CancellationToken);

        Assert.Equal("Probe", response.Player.Details.Name);
        Assert.Equal(42, response.Player.Details.PowerLevel);
        Assert.Equal("/api/v1/player", upstream.LastRequest?.RequestUri?.AbsolutePath);
        Assert.Equal("token", upstream.LastRequest?.Headers.GetValues("X-API-KEY").Single());
    }

    private sealed class CannedHandler(string body) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            });
        }
    }
}
