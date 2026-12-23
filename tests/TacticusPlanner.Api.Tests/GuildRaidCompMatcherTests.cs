using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Tests;

/// <summary>Which raid comp a lineup fields (spec: guild-raid-readiness).</summary>
public sealed class GuildRaidCompMatcherTests(GameCatalogApiFactory factory) : IClassFixture<GameCatalogApiFactory>
{
    private readonly IReadOnlyList<GameCatalogGuildRaidMetaCompView> served =
        factory.Services.GetRequiredService<IGameCatalogProvider>().Current.GuildRaidMetaView.Comps;

    [Fact]
    public void ACompWhoseCoreBelongsToAnotherCompsSignature()
    {
        Assert.Equal("Z'Kar", Match(served, "thousDaemonPrince", "tyranNeurothrope", "thousAhriman"));
        Assert.Equal("Neuro", Match(served, "tyranNeurothrope", "thousAhriman"));
    }

    [Fact]
    public void NoKnownComp()
    {
        // Core heroes without a signature field no comp.
        Assert.Null(Match(served, "admecMarshall", "admecManipulus"));
        Assert.Empty(GuildRaidCompMatcher.CompIds([Lineup("titus")], served));
    }

    [Fact]
    public void ATieGoesToTheEarlierCompAndASignatureInItsCoreCountsOnce()
    {
        GameCatalogGuildRaidMetaCompView[] comps = [Comp("First", "a", "a"), Comp("Second", "b", "b"), Comp("Third", "c", "a", "b")];

        Assert.Equal("First", Match(comps, "a", "b"));
        Assert.Equal("First", Match(comps, "b", "a"));
        Assert.Equal("Third", Match(comps, "a", "b", "c"));
    }

    [Fact]
    public void CompIdsAreDistinctInTheCatalogsOrder() =>
        Assert.Equal(
            ["AdMech", "Neuro"],
            GuildRaidCompMatcher.CompIds(
                [Lineup("tyranNeurothrope"), Lineup("titus"), Lineup("admecRuststalker"), Lineup("tyranNeurothrope")], served));

    private static string? Match(IReadOnlyList<GameCatalogGuildRaidMetaCompView> comps, params string[] heroes) =>
        GuildRaidCompMatcher.Match(Lineup(heroes), comps);

    private static HashSet<string> Lineup(params string[] heroes) => heroes.ToHashSet(StringComparer.Ordinal);

    private static GameCatalogGuildRaidMetaCompView Comp(string id, string signature, params string[] core) =>
        new(id, signature, core, [], []);
}
