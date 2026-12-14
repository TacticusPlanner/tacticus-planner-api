using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Features.Analytics;

/// <summary>
/// Reports <see cref="ProductEvent"/>s for a profile after the operation that produced them has committed. Derives
/// the profile's analytics id and routes every call through <see cref="ProductAnalyticsReporter.TryReport"/>, so no
/// failure here can change the request's outcome (specs/product-analytics-events/spec.md's "Analytics never affects
/// the operation that produced it").
/// </summary>
public sealed class ProductEventReporter(
    AnalyticsIdentityDeriver deriver,
    IProductAnalytics analytics,
    ILogger<ProductEventReporter> logger)
{
    public void Report(ProfileId profileId, params IEnumerable<ProductEvent> productEvents)
    {
        string? analyticsId = null;
        foreach (var productEvent in productEvents)
        {
            ProductAnalyticsReporter.TryReport(logger, productEvent.EventName, () =>
            {
                analyticsId ??= deriver.Derive(profileId, AnalyticsIdentityDeriver.PostHogDestination);
                analytics.Report(analyticsId, productEvent);
            });
        }
    }
}
