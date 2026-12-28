using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Mcp;
using TacticusPlanner.Domain.Goals;
using Xunit.Sdk;

namespace TacticusPlanner.Api.Tests;

public sealed class ProductAnalyticsTests
{
    [Fact]
    public void NoProjectTokenSelectsTheInertImplementation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Analytics:IdentityKey"] = Convert.ToBase64String(new byte[32]),
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAnalyticsFeature(configuration, validateOnStart: false);
        using var provider = services.BuildServiceProvider();

        var analytics = provider.GetRequiredService<IProductAnalytics>();

        Assert.IsType<NullProductAnalytics>(analytics);
        // Performs an event-emitting operation; no outbound request is possible since NullProductAnalytics
        // holds no HTTP client at all (specs/product-analytics-events/spec.md's "inert when not configured").
        analytics.AccountRegistered("some-analytics-id");
        analytics.GuildRegistered("some-analytics-id");
        analytics.Report("some-analytics-id", new ProjectCreated(HasTarget: false, IsFirst: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public void NotEnabledSelectsTheInertImplementationEvenWithAProjectToken(string? enabled)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Analytics:Enabled"] = enabled,
                ["Analytics:ProjectToken"] = "phc_test",
                ["Analytics:IdentityKey"] = Convert.ToBase64String(new byte[32]),
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAnalyticsFeature(configuration, validateOnStart: false);
        using var provider = services.BuildServiceProvider();

        Assert.IsType<NullProductAnalytics>(provider.GetRequiredService<IProductAnalytics>());
    }

    [Fact]
    public void EveryDeclaredEventMethodTakesOnlyTheAnalyticsIdAndATypedEvent()
    {
        // Structural check for design.md's "typed event methods, not a free-form property bag": there is no
        // parameter through which a caller could attach an account id, display name, or other free-text
        // property, so the privacy floor in specs/product-analytics-events/spec.md is a compile-time
        // property of IProductAnalytics rather than a convention call sites must remember to follow.
        var methods = typeof(IProductAnalytics).GetMethods();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
        {
            var parameters = method.GetParameters();
            Assert.Equal(typeof(string), parameters[0].ParameterType);
            Assert.Equal("analyticsId", parameters[0].Name);
            if (method.Name == nameof(IProductAnalytics.Report))
            {
                Assert.Equal(2, parameters.Length);
                Assert.Equal(typeof(ProductEvent), parameters[1].ParameterType);
            }
            else
            {
                Assert.Single(parameters);
            }
        });
    }

    [Fact]
    public void EveryProductEventTakesOnlyEnumsAndBooleans()
    {
        // The other half of the privacy floor: a ProductEvent can carry no id, name, count or text, only closed
        // values. Quantities are buckets (CountBucket, DaysBucket).
        var eventTypes = typeof(ProductEvent).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(ProductEvent)) && !type.IsAbstract)
            .ToList();

        Assert.NotEmpty(eventTypes);
        Assert.All(eventTypes, type =>
        {
            Assert.True(type.IsSealed, $"{type.Name} must be sealed.");
            var constructor = Assert.Single(type.GetConstructors());
            Assert.All(constructor.GetParameters(), parameter =>
                Assert.True(parameter.ParameterType.IsEnum || parameter.ParameterType == typeof(bool),
                    $"{type.Name}.{parameter.Name} is {parameter.ParameterType.Name}; only enums and booleans are allowed."));
        });
    }

    [Fact]
    public void EveryMcpToolIsReportedUnderItsOwnName()
    {
        var tools = typeof(RosterTool).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToList();

        Assert.NotEmpty(tools);
        Assert.All(tools, name =>
        {
            var tool = ToolCallReporting.ToolOf(name)
                ?? throw FailException.ForFailure($"Add {name} to {nameof(AiAppTool)}.");
            Assert.Equal(name, new AiAppToolCalled(AiApp.Claude, tool, AiAppToolOutcome.Ok).ToProperties()["tool"]);
        });
    }

    [Fact]
    public void EventNamesAndPropertyKeysAreSnakeCase()
    {
        ProductEvent[] events =
        [
            new AccountSetupCompleted(SetupStep.TacticusKey),
            new TacticusAccountConnected(ConnectionSource.V1Import, ConnectionOutcome.Rejected, IsFirst: true, KeyRejectionReason.InUse),
            new PlayerDataSynced(ConnectionSource.Sync, SyncOutcome.UpstreamUnavailable, IsFirst: false),
            new GoalCreated(GoalType.Rank, GoalEntityType.Mow, IsFirst: true, IsInSet: false, IsPaused: false),
            new GoalCompleted(GoalType.Ascension, GoalEntityType.Character, DaysBucket.SevenToTwentyNine),
            new GoalArchived(GoalType.Upgrade, GoalEntityType.Character, DaysBucket.UnderOne),
            new GoalDeleted(GoalType.Ability, GoalEntityType.Mow, GoalStatus.Paused, DaysBucket.NinetyPlus,
                GoalAttainment.NotReached, GoalDeleteSource.RowMenu),
            new ProjectCreated(HasTarget: true, IsFirst: false),
            new ProjectArchived(HasTarget: false, CountBucket.TwoToFive, CompletedShare.Some, DaysBucket.OneToSix),
            new ProjectDeleted(HasTarget: false, CountBucket.None, CompletedShare.None, DaysBucket.UnderOne, HasDeletedGoals: true),
            new AiAppConnected(AiApp.ClaudeCode),
            new AiAppDisconnected(AiApp.Claude),
            new AiAppToolCalled(AiApp.ClaudeCode, AiAppTool.GetRoster, AiAppToolOutcome.Refused),
        ];

        Assert.All(events, productEvent =>
        {
            Assert.Matches("^[a-z]+(_[a-z0-9]+)+$", productEvent.EventName);
            Assert.All(productEvent.ToProperties(), property =>
            {
                Assert.Matches("^[a-z]+(_[a-z0-9]+)*$", property.Key);
                if (property.Value is string text)
                    Assert.Matches("^[a-z0-9]+(_[a-z0-9]+)*$", text);
                else
                    Assert.IsType<bool>(property.Value);
            });
        });
    }

    [Fact]
    public void EnumValuesAreReportedInSnakeCase()
    {
        var connected = new TacticusAccountConnected(ConnectionSource.V1Import, ConnectionOutcome.Ok, IsFirst: true)
            .ToProperties();
        Assert.Equal("v1_import", connected["source"]);
        Assert.Equal("ok", connected["outcome"]);
        Assert.Equal(true, connected["is_first"]);
        Assert.DoesNotContain("reason", connected.Keys);

        var deleted = new GoalDeleted(GoalType.Unlock, GoalEntityType.Character, GoalStatus.Archived, DaysBucket.ThirtyToEightyNine,
                GoalAttainment.NotReached, GoalDeleteSource.ReachedCard)
            .ToProperties();
        Assert.Equal("unlock", deleted["goal_type"]);
        Assert.Equal("character", deleted["entity_type"]);
        Assert.Equal("archived", deleted["status"]);
        Assert.Equal("thirty_to_eighty_nine", deleted["days_open"]);
        Assert.Equal("not_reached", deleted["attainment"]);
        Assert.Equal("reached_card", deleted["source"]);

        Assert.Equal("tacticus_key", new AccountSetupCompleted(SetupStep.TacticusKey).ToProperties()["last_step"]);
    }

    [Theory]
    [InlineData(KeyRejectionReason.Malformed, "malformed")]
    [InlineData(KeyRejectionReason.Refused, "refused")]
    [InlineData(KeyRejectionReason.MissingScope, "missing_scope")]
    [InlineData(KeyRejectionReason.InUse, "in_use")]
    [InlineData(KeyRejectionReason.UpstreamUnavailable, "upstream_unavailable")]
    public void ARejectedKeyCarriesItsReason(KeyRejectionReason reason, string expected)
    {
        var rejected = new TacticusAccountConnected(
            ConnectionSource.Settings, ConnectionOutcome.Rejected, IsFirst: true, reason).ToProperties();

        Assert.Equal("rejected", rejected["outcome"]);
        Assert.Equal(expected, rejected["reason"]);
    }

    [Theory]
    [InlineData("NotReached", GoalAttainment.NotReached)]
    [InlineData("reached", GoalAttainment.Reached)]
    [InlineData("", GoalAttainment.Unknown)]
    [InlineData("Abandoned", GoalAttainment.Unknown)]
    [InlineData("99", GoalAttainment.Unknown)]
    public void ARequestValueThatIsNotDeclaredIsUnknown(string value, GoalAttainment expected)
    {
        var result = ProductEventValueParser.Parse<GoalAttainment>(value);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData(0, CountBucket.None)]
    [InlineData(1, CountBucket.One)]
    [InlineData(2, CountBucket.TwoToFive)]
    [InlineData(5, CountBucket.TwoToFive)]
    [InlineData(6, CountBucket.SixToTwenty)]
    [InlineData(20, CountBucket.SixToTwenty)]
    [InlineData(21, CountBucket.OverTwenty)]
    public void CountsAreBucketed(int count, CountBucket expected) =>
        Assert.Equal(expected, ProductEventBuckets.Count(count));

    [Theory]
    [InlineData(0.5, DaysBucket.UnderOne)]
    [InlineData(1, DaysBucket.OneToSix)]
    [InlineData(6.9, DaysBucket.OneToSix)]
    [InlineData(7, DaysBucket.SevenToTwentyNine)]
    [InlineData(30, DaysBucket.ThirtyToEightyNine)]
    [InlineData(90, DaysBucket.NinetyPlus)]
    public void DaysAreBucketed(double days, DaysBucket expected)
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, ProductEventBuckets.Days(start, start.AddDays(days)));
    }

    [Theory]
    [InlineData(0, 0, CompletedShare.None)]
    [InlineData(0, 3, CompletedShare.None)]
    [InlineData(1, 3, CompletedShare.Some)]
    [InlineData(3, 3, CompletedShare.All)]
    public void CompletedSharesAreBucketed(int completed, int total, CompletedShare expected) =>
        Assert.Equal(expected, ProductEventBuckets.Share(completed, total));
}
