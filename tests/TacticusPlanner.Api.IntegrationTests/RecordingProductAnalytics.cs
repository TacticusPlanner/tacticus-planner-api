using System.Collections.Concurrent;
using TacticusPlanner.Api.Features.Analytics;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Factory-owned recording analytics; never sends events to an external destination.</summary>
internal sealed class RecordingProductAnalytics : IProductAnalytics
{
    private readonly ConcurrentQueue<(string AnalyticsId, string EventName, ProductEvent? Event)> CapturedEvents = [];

    public void AccountRegistered(string analyticsId) => CapturedEvents.Enqueue((analyticsId, "account_registered", null));

    public void GuildRegistered(string analyticsId) => CapturedEvents.Enqueue((analyticsId, "guild_registered", null));

    public void Report(string analyticsId, ProductEvent productEvent) =>
        CapturedEvents.Enqueue((analyticsId, productEvent.EventName, productEvent));

    public IReadOnlyList<string> GetEvents(string analyticsId) => CapturedEvents
        .Where(captured => captured.AnalyticsId == analyticsId)
        .Select(captured => captured.EventName)
        .ToList();

    /// <summary>The reported <see cref="ProductEvent"/>s of one type for the analytics id, in report order.</summary>
    public IReadOnlyList<T> GetReported<T>(string analyticsId) where T : ProductEvent => CapturedEvents
        .Where(captured => captured.AnalyticsId == analyticsId)
        .Select(captured => captured.Event)
        .OfType<T>()
        .ToList();
}
