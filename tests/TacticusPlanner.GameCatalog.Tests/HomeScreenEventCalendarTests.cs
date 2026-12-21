using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class HomeScreenEventCalendarTests
{
    private static readonly string[] Added =
    [
        "purge-order", "squig-smash", "against-the-tide", "trait-boost-rapid-assault", "trait-boost-flying",
        "trait-boost-psyker", "for-the-dark-gods", "for-the-emperor",
        "11th-edition-week-1", "11th-edition-week-2", "11th-edition-week-3", "global-operation-imperator",
        "global-blood-tithe",
    ];

    // Stale-calendar guard: fails once no HSE run ends after "today" (UTC). Fix by authoring the next
    // announced runs in Data/curated/event-occurrences.json.
    [Fact]
    public void HseCalendarIsNotStale()
    {
        var snapshot = GameCatalogCompiler.Compile();
        var message = FindStaleCalendar(snapshot, DateTimeOffset.UtcNow);
        Assert.True(message is null, message);
    }

    [Fact]
    public void StaleCalendarHelperFailsForDateAfterLatestHseEnd()
    {
        var snapshot = GameCatalogCompiler.Compile();
        var hse = snapshot.EventDefinitions.Where(d => d.Type == "HomeScreenEvent").Select(d => d.Id).ToHashSet();
        var latest = snapshot.EventOccurrences.Where(o => hse.Contains(o.DefinitionId)).Max(o => o.EndUtc);

        Assert.Null(FindStaleCalendar(snapshot, latest.AddTicks(-1)));
        var message = FindStaleCalendar(snapshot, latest);
        Assert.NotNull(message);
        Assert.Contains(latest.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
    }

    // The runs themselves are curated data (Data/curated/event-occurrences.json), so the tests check their shape,
    // not each date.
    [Fact]
    public void HseRunsUseKnownDefinitionsAndNeverOverlapThemselves()
    {
        var snapshot = GameCatalogCompiler.Compile();
        var ids = snapshot.EventDefinitions.Where(d => d.Type == "HomeScreenEvent").Select(d => d.Id).ToHashSet();
        foreach (var id in Added)
            Assert.Contains($"hse-{id}", ids);

        var runs = snapshot.EventOccurrences.Where(o => ids.Contains(o.DefinitionId)).ToArray();
        Assert.NotEmpty(runs);
        Assert.All(runs, run => Assert.True(run.EndUtc > run.StartUtc, run.Id));
        Assert.All(runs.GroupBy(run => run.DefinitionId), group =>
        {
            var ordered = group.OrderBy(run => run.StartUtc).ToArray();
            Assert.All(ordered.Zip(ordered.Skip(1)), pair => Assert.True(pair.First.EndUtc <= pair.Second.StartUtc, $"{pair.First.Id} overlaps {pair.Second.Id}"));
        });
    }

    private static string? FindStaleCalendar(GameCatalogCompilation snapshot, DateTimeOffset now)
    {
        var hse = snapshot.EventDefinitions.Where(d => d.Type == "HomeScreenEvent").Select(d => d.Id).ToHashSet();
        var latest = snapshot.EventOccurrences.Where(o => hse.Contains(o.DefinitionId)).Max(o => o.EndUtc);
        return latest > now
            ? null
            : $"No Home Screen Event occurrence ends after {now:O}; latest HSE end is {latest:O}. Author the next announced runs in event-occurrences.json.";
    }
}
