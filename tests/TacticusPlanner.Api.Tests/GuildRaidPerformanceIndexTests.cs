using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;

namespace TacticusPlanner.Api.Tests;

/// <summary>The PI formula the summary and the history share (spec: guild-raid-performance).</summary>
public sealed class GuildRaidPerformanceIndexTests
{
    private const double Tolerance = 1e-9;

    [Fact]
    public void AccumulatedFiguresGiveTheMeanOfThePerHitRatios()
    {
        var random = new Random(928);
        var hits = Enumerable.Range(0, 400)
            .Select(_ => (Player: random.Next(8), Enemy: Enemy(random.Next(5)), Damage: random.Next(1, 40_000_000)))
            .ToList();
        var averages = GuildRaidPerformanceIndex.Averages(hits.Select(hit => new GuildRaidEnemyDamage(hit.Enemy, 1, hit.Damage)));

        foreach (var player in hits.GroupBy(hit => hit.Player))
        {
            var perHit = player.Average(hit =>
                hit.Damage / hits.Where(other => other.Enemy == hit.Enemy).Average(other => (double)other.Damage));
            var accumulated = player.GroupBy(hit => hit.Enemy)
                .Select(group => new GuildRaidEnemyDamage(group.Key, group.Count(), group.Sum(hit => (long)hit.Damage)));

            Assert.Equal(perHit, GuildRaidPerformanceIndex.Of(accumulated, averages)!.Value, Tolerance);
        }
    }

    [Fact]
    public void AnEnemyAveragingZeroAddsNothing()
    {
        GuildRaidEnemyDamage[] hits = [new(Enemy(0), 2, 0), new(Enemy(1), 1, 100)];
        var averages = GuildRaidPerformanceIndex.Averages(hits);

        Assert.Equal(1.0, GuildRaidPerformanceIndex.Of(hits, averages)!.Value, Tolerance);
        Assert.Null(GuildRaidPerformanceIndex.Of(hits[..1], averages));
    }

    [Fact]
    public void TheOrderOfTheHitsDoesNotChangeTheFigure()
    {
        var hits = Enumerable.Range(0, 5).Select(set => new GuildRaidEnemyDamage(Enemy(set), 3, 1_000_003 + (set * 77))).ToList();
        var averages = Enumerable.Range(0, 5).ToDictionary(Enemy, set => 333_333.1 + set);

        Assert.Equal(GuildRaidPerformanceIndex.Of(hits, averages), GuildRaidPerformanceIndex.Of(Enumerable.Reverse(hits), averages));
    }

    private static GuildRaidEnemyPosition Enemy(int set) => new(GuildRaidDifficulty.Legendary, set, 0);
}
