using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Refit;
using TacticusPlanner.Api.Features.V1Import;
using TacticusPlanner.ServiceDefaults;
using TacticusPlanner.TacticusApi;

namespace TacticusPlanner.Api.Tests;

public sealed class HttpClientDefaultsTests
{
    private const string ProbeClientName = "probe";

    [Theory]
    [InlineData("GET", true)]
    [InlineData("POST", false)]
    public async Task StandardResilienceRetriesOnlySafeMethods(string method, bool retried)
    {
        var upstream = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        builder.Services.AddHttpClient(ProbeClientName).ConfigurePrimaryHttpMessageHandler(() => upstream);
        builder.Services.PostConfigureAll<HttpStandardResilienceOptions>(options => options.Retry.Delay = TimeSpan.Zero);
        using var host = builder.Build();
        var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient(ProbeClientName);

        using var request = new HttpRequestMessage(new HttpMethod(method), "https://upstream.example.test/resource");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        if (retried)
        {
            Assert.True(upstream.Calls > 1);
        }
        else
        {
            Assert.Equal(1, upstream.Calls);
        }
    }

    [Fact]
    public void TacticusClientHasItsOwnTimeouts()
    {
        using var host = BuildTacticusHost();

        var options = TacticusResilienceOptions(host);

        Assert.Equal(TacticusPlanner.TacticusApi.DependencyInjection.AttemptTimeout, options.AttemptTimeout.Timeout);
        Assert.Equal(TacticusPlanner.TacticusApi.DependencyInjection.TotalRequestTimeout, options.TotalRequestTimeout.Timeout);

        // One standard handler: this client's, not the shared default's 30 s one around it.
        var resilienceHandlers = 0;
        HttpMessageHandler? handler = host.Services.GetRequiredService<IHttpMessageHandlerFactory>()
            .CreateHandler(UniqueName.ForType<ITacticusApi>());
        while (handler is DelegatingHandler delegating)
        {
            resilienceHandlers += delegating.GetType().Name == "ResilienceHandler" ? 1 : 0;
            handler = delegating.InnerHandler;
        }

        Assert.Equal(1, resilienceHandlers);
    }

    [Fact]
    public async Task TacticusTimeoutsApplyToItsResilienceHandler()
    {
        // Shrinks the client's options to show that its handler reads them, without waiting 15 s.
        using var host = BuildTacticusHost(
            new HangingHandler(),
            options =>
            {
                options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(100);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromMilliseconds(300);
                options.Retry.Delay = TimeSpan.Zero;
            });
        var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient(UniqueName.ForType<ITacticusApi>());
        var started = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAsync<Polly.Timeout.TimeoutRejectedException>(
            () => client.GetAsync(new Uri("/api/v1/player", UriKind.Relative), TestContext.Current.CancellationToken));

        // The shared default would allow 10 s per attempt and 30 s in total.
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5), $"Took {started.Elapsed}.");
    }

    private static IHost BuildTacticusHost(
        HttpMessageHandler? upstream = null,
        Action<HttpStandardResilienceOptions>? postConfigure = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        builder.Services.AddTacticusApi("https://api.tacticus.example.test");
        if (upstream is not null)
        {
            builder.Services.AddHttpClient(UniqueName.ForType<ITacticusApi>()).ConfigurePrimaryHttpMessageHandler(() => upstream);
        }

        if (postConfigure is not null)
        {
            builder.Services.PostConfigure($"{UniqueName.ForType<ITacticusApi>()}-standard", postConfigure);
        }

        return builder.Build();
    }

    private static HttpStandardResilienceOptions TacticusResilienceOptions(IHost host) =>
        host.Services.GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>()
            .Get($"{UniqueName.ForType<ITacticusApi>()}-standard");

    [Fact]
    public async Task TacticusClientStillRetriesOnlySafeMethods()
    {
        var upstream = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        using var host = BuildTacticusHost(upstream, options => options.Retry.Delay = TimeSpan.Zero);
        var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient(UniqueName.ForType<ITacticusApi>());

        using (var post = new HttpRequestMessage(HttpMethod.Post, "/api/v1/player"))
        using (await client.SendAsync(post, TestContext.Current.CancellationToken))
        {
            Assert.Equal(1, upstream.Calls);
        }

        using var get = new HttpRequestMessage(HttpMethod.Get, "/api/v1/player");
        using var response = await client.SendAsync(get, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(upstream.Calls > 2);
    }

    [Fact]
    public void V1ClientBoundsTheResponseBufferAndDoesNotFollowRedirects()
    {
        using var provider = new ServiceCollection()
            .AddTacticusV1Client("https://v1.example.test", "functions-key")
            .BuildServiceProvider();

        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(TacticusV1Client.HttpClientName);
        Assert.Equal(TacticusV1ClientRegistration.MaxResponseContentBufferSize, client.MaxResponseContentBufferSize);

        HttpMessageHandler? handler = provider.GetRequiredService<IHttpMessageHandlerFactory>()
            .CreateHandler(TacticusV1Client.HttpClientName);
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler;
        }

        var primary = Assert.IsType<SocketsHttpHandler>(handler);
        Assert.False(primary.AllowAutoRedirect);
    }

    [Fact]
    public async Task V1ProfileOverTheBufferLimitIsTreatedAsUnreadable()
    {
        var oversized = new string(' ', (int)TacticusV1ClientRegistration.MaxResponseContentBufferSize + 1);
        var services = new ServiceCollection().AddTacticusV1Client("https://v1.example.test", "functions-key");
        services.AddHttpClient(TacticusV1Client.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new StaticBodyHandler(oversized));
        using var provider = services.BuildServiceProvider();

        var profile = await new TacticusV1Client(provider.GetRequiredService<IHttpClientFactory>())
            .GetProfileAsync("token", TestContext.Current.CancellationToken);

        Assert.Null(profile);
    }

    private sealed class StaticBodyHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Unreachable.");
        }
    }

    private sealed class CountingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        private int calls;

        public int Calls => calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
