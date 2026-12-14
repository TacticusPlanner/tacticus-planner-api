using System.Text.Json;
using System.Text.Json.Serialization;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Tests;

/// <summary>The summary's figures (spec: guild-raid-performance), checked against the JSON fixtures the web shares.</summary>
public sealed class GuildRaidSummaryCalculatorTests
{
    private const double Tolerance = 1e-5;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static TheoryData<string> Fixtures() =>
        [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "GuildRaidSummary"), "*.json")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void MatchesTheSharedFixture(string name)
    {
        var fixture = JsonSerializer.Deserialize<Fixture>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "GuildRaidSummary", name)), Json)!;
        var attacks = fixture.Hits.Select((hit, index) => Attack(hit, index)).ToList();
        var players = fixture.Hits.Select(hit => hit.Player).Distinct()
            .ToDictionary(player => player, player => new GuildRaidPlayerRef(Guid.NewGuid(), player, player == fixture.Caller, false));
        var playerOf = attacks.Zip(fixture.Hits).ToDictionary(pair => pair.First, pair => players[pair.Second.Player]);

        // The fixtures predate the exclusion; JSON without it means none.
        var filter = fixture.Filter with { ExcludedPlayers = fixture.Filter.ExcludedPlayers ?? [] };
        var sections = GuildRaidSummaryCalculator.Compute(
            attacks, attack => playerOf[attack], fixture.Access, filter, GuildRaidBosses.BossOf(attacks, null));

        if (fixture.Expected.Enemies is { } enemies)
        {
            Assert.Equal(enemies.Count, sections.Enemies!.Count);
            foreach (var (expected, actual) in enemies.Zip(sections.Enemies))
            {
                Assert.Equal(
                    (expected.UnitSetId, expected.Difficulty, (int?)expected.Hits, (int?)expected.Players, (int?)expected.MaxDamage),
                    (actual.UnitSetId, actual.Difficulty, actual.Hits, actual.Players, actual.MaxDamage));
                Assert.Equal(expected.AverageDamage, actual.AverageDamage, Tolerance);
                if (expected.TopHits is { } topHits)
                {
                    Assert.Equal(
                        topHits.Select(hit => (hit.Damage, hit.Player, hit.HasUnits)),
                        actual.TopHits!.Select(hit => (hit.Damage, hit.Player?.Label, hit.Units is not null)));
                }
            }
        }

        if (fixture.Expected.Comps is { } comps)
        {
            Assert.Equal(comps.Count, sections.Comps!.Count);
            foreach (var (expected, actual) in comps.Zip(sections.Comps))
            {
                Assert.Equal((expected.UnitSetId, expected.Difficulty, expected.Players, expected.Hits),
                    (actual.UnitSetId, actual.Difficulty, actual.Players, actual.Hits));
                Assert.Equal(expected.Heroes, actual.Heroes);
                Assert.Equal(expected.AverageDamage, actual.AverageDamage, Tolerance);
            }
        }

        if (fixture.Expected.Players is { } expectedPlayers)
        {
            Assert.Equal(expectedPlayers.Count, sections.Players!.Count);
            foreach (var (expected, actual) in expectedPlayers.Zip(sections.Players))
            {
                Assert.Equal((expected.Player, expected.Hits, expected.Damage), (actual.Player.Label, actual.Hits, actual.Damage));
                Assert.Equal(expected.Pi, actual.Pi!.Value, Tolerance);
            }
        }
    }

    /// <summary>One main-boss hit on every set of the given rarities (sets 0-based, bosses named as in
    /// <see cref="Season"/>).</summary>
    private static GuildRaidAttack[] HitsOnEverySet(params (GuildRaidDifficulty Difficulty, int Sets)[] tiers) =>
        [.. tiers
            .SelectMany(tier => Enumerable.Range(0, tier.Sets).Select(set => (tier.Difficulty, Set: set)))
            .Select((position, index) => Attack(
                new Hit("A", $"{position.Difficulty}-{position.Set}", position.Difficulty, 1) { Set = position.Set }, index))];

    [Fact]
    public void AGuildInTheLoopGetsTheLoop()
    {
        // Legendary 1-5 and Mythic 1-3 (sets 0-based), plus Epic sets that never make the loop.
        var catalog = Season(
            (GuildRaidDifficulty.Epic, 4), (GuildRaidDifficulty.Legendary, 5), (GuildRaidDifficulty.Mythic, 3));
        var attacks = HitsOnEverySet(
            (GuildRaidDifficulty.Epic, 4), (GuildRaidDifficulty.Legendary, 5), (GuildRaidDifficulty.Mythic, 3));

        Assert.Equal(
            [
                new GuildRaidBossPick("Legendary-3", GuildRaidDifficulty.Legendary),
                new GuildRaidBossPick("Legendary-4", GuildRaidDifficulty.Legendary),
                new GuildRaidBossPick("Mythic-0", GuildRaidDifficulty.Mythic),
                new GuildRaidBossPick("Mythic-1", GuildRaidDifficulty.Mythic),
                new GuildRaidBossPick("Mythic-2", GuildRaidDifficulty.Mythic),
            ],
            GuildRaidBosses.Automatic(attacks, GuildRaidBosses.BossOf(attacks, catalog)));
    }

    [Fact]
    public void AHigherMythicSetMovesTheLoop()
    {
        var attacks = HitsOnEverySet((GuildRaidDifficulty.Legendary, 5), (GuildRaidDifficulty.Mythic, 4));

        Assert.Equal(
            ["Legendary-4", "Mythic-0", "Mythic-1", "Mythic-2", "Mythic-3"],
            GuildRaidBosses.Automatic(attacks, GuildRaidBosses.BossOf(attacks, null)).Select(pick => pick.BossId));
    }

    [Fact]
    public void ASeasonWithoutHitsHasNoAutomaticPick()
    {
        var catalog = Season((GuildRaidDifficulty.Legendary, 5), (GuildRaidDifficulty.Mythic, 3));

        Assert.Empty(GuildRaidBosses.Automatic([], GuildRaidBosses.BossOf([], catalog)));
    }

    [Fact]
    public void AGuildBelowTheLoopGetsTheHighestSetsItHit()
    {
        // The catalog's loop is Mythic 1-3 and Legendary 4-5, but the guild only reached Legendary 3 (sets 0-based); its
        // prime hit on Legendary 3 counts for that set's boss.
        var catalog = Season(
            (GuildRaidDifficulty.Epic, 5), (GuildRaidDifficulty.Legendary, 5), (GuildRaidDifficulty.Mythic, 3));
        var attacks = new[]
        {
            Attack(new Hit("A", "Epic-2", GuildRaidDifficulty.Epic, 1) { Set = 2 }, 0),
            Attack(new Hit("A", "Epic-3", GuildRaidDifficulty.Epic, 1) { Set = 3 }, 1),
            Attack(new Hit("A", "Epic-4", GuildRaidDifficulty.Epic, 1) { Set = 4 }, 2),
            Attack(new Hit("A", "Legendary-0", GuildRaidDifficulty.Legendary, 1), 3),
            Attack(new Hit("A", "Legendary-1", GuildRaidDifficulty.Legendary, 1) { Set = 1 }, 4),
            Attack(new Hit("A", "prime", GuildRaidDifficulty.Legendary, 1)
            {
                Set = 2,
                EncounterType = GuildRaidEncounterType.SideBoss,
                EncounterIndex = 1,
            }, 5),
        };

        Assert.Equal(
            [
                new GuildRaidBossPick("Epic-3", GuildRaidDifficulty.Epic),
                new GuildRaidBossPick("Epic-4", GuildRaidDifficulty.Epic),
                new GuildRaidBossPick("Legendary-0", GuildRaidDifficulty.Legendary),
                new GuildRaidBossPick("Legendary-1", GuildRaidDifficulty.Legendary),
                new GuildRaidBossPick("Legendary-2", GuildRaidDifficulty.Legendary),
            ],
            GuildRaidBosses.Automatic(attacks, GuildRaidBosses.BossOf(attacks, catalog)));
    }

    [Fact]
    public void ThePrimesBossIsTheBossTheSeasonFoughtOnItsSet()
    {
        // Today's catalog has Belisarius on Mythic 2 (set 1), but this older season of the configuration fought Avatar
        // there: the season's own boss hit decides, so the primes and the automatic pick follow Avatar.
        var catalog = Positions(
            (GuildRaidDifficulty.Mythic, 1, "GuildBoss10Boss1AdmecBelisarius", "GuildBoss10MiniBoss1AdmecMarshall"));
        var boss = Attack(new Hit("A", "GuildBoss8Boss1EldarAvatar", GuildRaidDifficulty.Mythic, 1) { Set = 1 }, 0);
        var prime = Attack(new Hit("A", "GuildBoss8MiniBoss1EldarAutarch", GuildRaidDifficulty.Mythic, 1)
        {
            Set = 1,
            EncounterType = GuildRaidEncounterType.SideBoss,
            EncounterIndex = 1,
        }, 1);
        GuildRaidAttack[] attacks = [prime, boss];
        var bossOf = GuildRaidBosses.BossOf(attacks, catalog);

        Assert.Equal("GuildBoss8Boss1EldarAvatar", bossOf(prime));
        Assert.Equal(
            [new GuildRaidBossPick("GuildBoss8Boss1EldarAvatar", GuildRaidDifficulty.Mythic)],
            GuildRaidBosses.Automatic(attacks, bossOf));
    }

    [Fact]
    public void ACatalogSetWithoutThePrimeDoesNotNameItsBoss()
    {
        // Without a boss hit on the set, today's catalog names the boss only where that set still has the prime.
        var catalog = Positions(
            (GuildRaidDifficulty.Mythic, 0, "GuildBoss8Boss1EldarAvatar", "GuildBoss8MiniBoss2EldarFarseer"),
            (GuildRaidDifficulty.Mythic, 1, "GuildBoss10Boss1AdmecBelisarius", "GuildBoss10MiniBoss2AdmecManipulus"));
        GuildRaidAttack PrimeOn(int set, int index) => Attack(
            new Hit("A", "GuildBoss8MiniBoss2EldarFarseer", GuildRaidDifficulty.Mythic, 1)
            {
                Set = set,
                EncounterType = GuildRaidEncounterType.SideBoss,
                EncounterIndex = 2,
            }, index);
        GuildRaidAttack[] attacks = [PrimeOn(0, 0), PrimeOn(1, 1)];
        var bossOf = GuildRaidBosses.BossOf(attacks, catalog);

        Assert.Equal("GuildBoss8Boss1EldarAvatar", bossOf(attacks[0]));
        Assert.Null(bossOf(attacks[1]));
    }

    [Fact]
    public void WithoutTheCatalogTheSetsWithHitsMakeTheLoop()
    {
        var attacks = new[]
        {
            Attack(new Hit("A", "b0", GuildRaidDifficulty.Legendary, 1), 0),
            Attack(new Hit("A", "b1", GuildRaidDifficulty.Legendary, 1) { Set = 1 }, 1),
            Attack(new Hit("A", "b1", GuildRaidDifficulty.Legendary, 1) { Set = 1 }, 2),
            Attack(new Hit("A", "b2", GuildRaidDifficulty.Legendary, 1) { Set = 2 }, 3),
        };

        Assert.Equal(
            ["b0", "b1", "b2"],
            GuildRaidBosses.Automatic(attacks, GuildRaidBosses.BossOf(attacks, null)).Select(pick => pick.BossId));
        Assert.Empty(GuildRaidBosses.Automatic([], _ => null));
    }

    [Fact]
    public void TwoPrimesWithTheSameUnitAreTwoEnemies()
    {
        Hit Menhir(int index, int damage) => new("A", "menhir", GuildRaidDifficulty.Mythic, damage)
        {
            Set = 1,
            EncounterType = GuildRaidEncounterType.SideBoss,
            EncounterIndex = index,
        };
        var attacks = new[]
        {
            Attack(new Hit("A", "silentKing", GuildRaidDifficulty.Mythic, 500) { Set = 1 }, 0),
            Attack(Menhir(1, 100), 1),
            Attack(Menhir(1, 300), 2),
            Attack(Menhir(2, 50), 3),
        };
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        var filter = new GuildRaidSummaryFilter(
            [new GuildRaidBossPick("silentKing", GuildRaidDifficulty.Mythic)], false,
            GuildRaidEncounterFilter.All, GuildRaidDamageFilter.All, GuildRaidKillsFilter.Include, []);
        var me = new GuildRaidPlayerRef(Guid.NewGuid(), "A", true, false);

        var sections = GuildRaidSummaryCalculator.Compute(attacks, _ => me, GuildRaidAccess.WholeGuild, filter, bossOf);

        Assert.Equal(
            [("silentKing", 0, 1, 500.0), ("menhir", 1, 2, 200.0), ("menhir", 2, 1, 50.0)],
            sections.Enemies!.Select(enemy => (enemy.UnitSetId, enemy.EncounterIndex, enemy.Hits ?? 0, enemy.AverageDamage)));
        Assert.Equal(
            [(1, 0), (1, 1), (1, 2)],
            sections.Players!.Single().Enemies.Select(enemy => (enemy.Set, enemy.EncounterIndex)));
    }

    /// <summary>A catalog season with sets 0 to count-1 per rarity, each led by a boss named after its position.</summary>
    private static GameCatalogRaidBossSeasonView Positions(
        params (GuildRaidDifficulty Difficulty, int Set, string Boss, string Prime)[] positions) =>
        new("cfg", [.. positions.GroupBy(position => position.Difficulty).Select(tier => new GameCatalogRaidBossTierView(
            (int)tier.Key,
            [.. tier.Select(position => new GameCatalogRaidBossSetView(position.Set, "chest", 0, [
                new GameCatalogRaidBossEncounterView(0, "Boss", "board", 0, position.Boss, 1, null, [], [], []),
                new GameCatalogRaidBossEncounterView(1, "SideBoss", "board", 0, position.Prime, 1, null, [], [], []),
            ]))]))]);

    private static GameCatalogRaidBossSeasonView Season(params (GuildRaidDifficulty Difficulty, int Sets)[] tiers) =>
        new("cfg", [.. tiers.Select(tier => new GameCatalogRaidBossTierView(
            (int)tier.Difficulty,
            [.. Enumerable.Range(0, tier.Sets).Select(set => new GameCatalogRaidBossSetView(set, "chest", 0, [
                new GameCatalogRaidBossEncounterView(0, "Boss", "board", 0, $"{tier.Difficulty}-{set}", 1, null, [], [], []),
                new GameCatalogRaidBossEncounterView(1, "SideBoss", "board", 0, "prime", 1, null, [], [], []),
            ]))]))]);

    [Fact]
    public void FilterSelectsEncountersDamageAndKills()
    {
        var bomb = Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 1) { DamageType = GuildRaidDamageType.Bomb }, 0);
        var kill = Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 1) { RemainingHp = 0 }, 1);
        var prime = Attack(new Hit("A", "prime", GuildRaidDifficulty.Legendary, 1) { EncounterType = GuildRaidEncounterType.SideBoss }, 2);
        var everything = new GuildRaidSummaryFilter(
            [new GuildRaidBossPick("boss", GuildRaidDifficulty.Legendary)], false,
            GuildRaidEncounterFilter.All, GuildRaidDamageFilter.All, GuildRaidKillsFilter.Include, []);

        Assert.True(GuildRaidSummaryCalculator.Matches(bomb, everything));
        Assert.False(GuildRaidSummaryCalculator.Matches(bomb, everything with { Damage = GuildRaidDamageFilter.Battle }));
        Assert.False(GuildRaidSummaryCalculator.Matches(kill, everything with { Kills = GuildRaidKillsFilter.Exclude }));
        Assert.False(GuildRaidSummaryCalculator.Matches(prime, everything with { Encounters = GuildRaidEncounterFilter.Boss }));
        Assert.True(GuildRaidSummaryCalculator.Matches(prime, everything with { Encounters = GuildRaidEncounterFilter.Primes }));
        var bossOf = GuildRaidBosses.BossOf([bomb, kill, prime], null);
        Assert.True(GuildRaidSummaryCalculator.Matcher(everything, bossOf, _ => Guid.Empty)(prime));
        Assert.False(GuildRaidSummaryCalculator.Matcher(
            everything with { Bosses = [new GuildRaidBossPick("boss", GuildRaidDifficulty.Mythic)] }, bossOf, _ => Guid.Empty)(prime));
    }

    [Fact]
    public void APrimeHitBelongsToTheBossOfItsSetInTheCatalog()
    {
        var prime = Attack(new Hit("A", "primeLeft", GuildRaidDifficulty.Legendary, 1)
        {
            Set = 2,
            EncounterType = GuildRaidEncounterType.SideBoss,
            EncounterIndex = 1,
        }, 0);
        // The configuration tier is the rarity: the hit's loop-counting tier (3) must not pick the Epic set.
        var catalog = new GameCatalogRaidBossSeasonView("cfg", [
            new GameCatalogRaidBossTierView((int)GuildRaidDifficulty.Epic, [
                new GameCatalogRaidBossSetView(2, "chest", 0, [
                    new GameCatalogRaidBossEncounterView(0, "Boss", "board", 0, "guildBossEpic", 1, null, [], [], []),
                ]),
            ]),
            new GameCatalogRaidBossTierView((int)GuildRaidDifficulty.Legendary, [
                new GameCatalogRaidBossSetView(2, "chest", 0, [
                    new GameCatalogRaidBossEncounterView(1, "SideBoss", "board", 0, "primeLeft", 1, null, [], [], []),
                    new GameCatalogRaidBossEncounterView(0, "Boss", "board", 0, "guildBossMagnus", 1, null, [], [], []),
                ]),
            ]),
        ]);

        Assert.Equal("guildBossMagnus", GuildRaidBosses.BossOf([prime], catalog)(prime));
        Assert.Null(GuildRaidBosses.BossOf([prime], null)(prime));
    }

    [Fact]
    public void WithoutTheCatalogAPrimeBelongsToTheBossHitOnItsRarityAndSet()
    {
        var boss = Attack(new Hit("A", "guildBossMagnus", GuildRaidDifficulty.Legendary, 1) { Set = 2 }, 0);
        var prime = Attack(new Hit("A", "primeLeft", GuildRaidDifficulty.Legendary, 1)
        {
            Set = 2,
            EncounterType = GuildRaidEncounterType.SideBoss,
            EncounterIndex = 1,
        }, 1);
        var otherSet = Attack(new Hit("A", "primeRight", GuildRaidDifficulty.Legendary, 1)
        {
            Set = 3,
            EncounterType = GuildRaidEncounterType.SideBoss,
            EncounterIndex = 2,
        }, 2);

        var bossOf = GuildRaidBosses.BossOf([boss, prime, otherSet], null);

        Assert.Equal(("guildBossMagnus", "guildBossMagnus", (string?)null), (bossOf(boss), bossOf(prime), bossOf(otherSet)));
        Assert.Equal([new GuildRaidAvailableBoss("guildBossMagnus", GuildRaidDifficulty.Legendary, 2)],
            GuildRaidBosses.Available([boss, prime, otherSet], bossOf));
    }

    [Theory]
    [InlineData("guildBossMagnus:Legendary", true)]
    [InlineData("guildBossMagnus:mythic", true)]
    [InlineData("guildBossMagnus", false)]
    [InlineData(":Legendary", false)]
    [InlineData("guildBossMagnus:", false)]
    [InlineData("guildBossMagnus:Godly", false)]
    [InlineData("guildBossMagnus:4", false)]
    public void BossPicksAreBossIdColonRarity(string value, bool valid) =>
        Assert.Equal(valid, GuildRaidBossPick.TryParse(value, out _));

    [Fact]
    public void LoopsStartWhenTheRarityOrTheSetGoesBack()
    {
        var hits = new (GuildRaidDifficulty Difficulty, int Set, GuildRaidEncounterType Type, int Index, GuildRaidDamageType Damage)[]
        {
            (GuildRaidDifficulty.Epic, 4, GuildRaidEncounterType.Boss, 0, GuildRaidDamageType.Battle),
            (GuildRaidDifficulty.Legendary, 0, GuildRaidEncounterType.Boss, 0, GuildRaidDamageType.Battle),
            (GuildRaidDifficulty.Legendary, 0, GuildRaidEncounterType.SideBoss, 1, GuildRaidDamageType.Battle),
            (GuildRaidDifficulty.Legendary, 1, GuildRaidEncounterType.SideBoss, 2, GuildRaidDamageType.Battle),
            (GuildRaidDifficulty.Mythic, 0, GuildRaidEncounterType.Boss, 0, GuildRaidDamageType.Bomb),
            (GuildRaidDifficulty.Legendary, 0, GuildRaidEncounterType.Boss, 0, GuildRaidDamageType.Battle),
        };
        var attacks = hits.Select((hit, index) => Attack(
            new Hit("A", hit.Type == GuildRaidEncounterType.Boss ? "boss" : "prime", hit.Difficulty, 1)
            {
                Set = hit.Set,
                EncounterType = hit.Type,
                EncounterIndex = hit.Index,
                DamageType = hit.Damage,
            }, index)).ToList();

        var loops = GuildRaidSummaryCalculator.Loops(attacks);

        Assert.Equal(
            [
                (1, "boss", GuildRaidDifficulty.Legendary, 0, 1, 1, 0),
                (1, null, GuildRaidDifficulty.Legendary, 1, 0, 0, 1),
                (1, "boss", GuildRaidDifficulty.Mythic, 0, 0, 0, 0),
                (2, "boss", GuildRaidDifficulty.Legendary, 0, 1, 0, 0),
            ],
            loops.Select(loop => (loop.Loop, loop.UnitSetId, loop.Difficulty, loop.Set, loop.BossHits, loop.LeftPrimeHits, loop.RightPrimeHits)));
    }

    [Fact]
    public void HitsInTheSameSecondKeepOneLoopOrderWhateverTheReadOrder()
    {
        // A Mythic and a Legendary hit finish in the same second: Mythic then Legendary starts a second loop,
        // Legendary then Mythic does not. The hit id decides, not the order the hits were read in.
        var mythic = Attack(new Hit("A", "boss", GuildRaidDifficulty.Mythic, 1), 0);
        var legendary = Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 1), 0);
        mythic.Id = GuildRaidAttackId.From(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        legendary.Id = GuildRaidAttackId.From(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        var oneWay = GuildRaidSummaryCalculator.Loops([mythic, legendary]);
        var otherWay = GuildRaidSummaryCalculator.Loops([legendary, mythic]);

        Assert.Equal(2, oneWay.Max(loop => loop.Loop));
        Assert.Equal(
            oneWay.Select(loop => (loop.Loop, loop.Difficulty)),
            otherWay.Select(loop => (loop.Loop, loop.Difficulty)));
    }

    [Fact]
    public void EnemiesComeInFightOrderWithEachPrimeUnderItsBoss()
    {
        var attacks = new[]
        {
            Attack(new Hit("A", "primeLeft", GuildRaidDifficulty.Legendary, 100)
            {
                Set = 2, EncounterType = GuildRaidEncounterType.SideBoss, EncounterIndex = 1,
            }, 0),
            Attack(new Hit("A", "guildBossAvatarMagnus", GuildRaidDifficulty.Legendary, 200) { Set = 2 }, 1),
            Attack(new Hit("A", "guildBossAvatarMortarion", GuildRaidDifficulty.Legendary, 300), 2),
            // The same prime in a later set without a known boss: its own position, which no pair matches.
            Attack(new Hit("A", "primeLeft", GuildRaidDifficulty.Legendary, 100)
            {
                Set = 4, EncounterType = GuildRaidEncounterType.SideBoss, EncounterIndex = 1,
            }, 3),
        };
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        var filter = new GuildRaidSummaryFilter(
            GuildRaidBosses.Automatic(attacks, bossOf), true,
            GuildRaidEncounterFilter.All, GuildRaidDamageFilter.All, GuildRaidKillsFilter.Include, []);
        var me = new GuildRaidPlayerRef(Guid.NewGuid(), "A", true, false);

        var enemies = GuildRaidSummaryCalculator.Compute(attacks, _ => me, GuildRaidAccess.WholeGuild, filter, bossOf).Enemies!;

        Assert.Equal(
            [
                ("guildBossAvatarMortarion", "guildBossAvatarMortarion", 0, 0),
                ("guildBossAvatarMagnus", "guildBossAvatarMagnus", 2, 0),
                ("primeLeft", "guildBossAvatarMagnus", 2, 1),
            ],
            enemies.Select(enemy => (enemy.UnitSetId, enemy.BossId, enemy.Set, enemy.EncounterIndex)));
    }

    [Fact]
    public void OverallIsTheWholeFilterAndAverageOnlyAtOwn()
    {
        var attacks = new[]
        {
            Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 100), 0),
            Attack(new Hit("B", "boss", GuildRaidDifficulty.Legendary, 200), 1),
            Attack(new Hit("A", "boss2", GuildRaidDifficulty.Legendary, 600) { Set = 1 }, 2),
        };
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        var filter = new GuildRaidSummaryFilter(
            GuildRaidBosses.Automatic(attacks, bossOf), true,
            GuildRaidEncounterFilter.Boss, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude, []);
        var a = new GuildRaidPlayerRef(Guid.NewGuid(), "A", true, false);
        var b = new GuildRaidPlayerRef(Guid.NewGuid(), "B", false, false);
        GuildRaidPlayerRef PlayerOf(GuildRaidAttack attack) => attack == attacks[1] ? b : a;

        var whole = GuildRaidSummaryCalculator.Compute(attacks, PlayerOf, GuildRaidAccess.WholeGuild, filter, bossOf).Overall!;
        var own = GuildRaidSummaryCalculator.Compute(attacks, PlayerOf, GuildRaidAccess.Own, filter, bossOf).Overall!;

        Assert.Equal(((int?)3, (int?)2, 300.0, (int?)600), (whole.Hits, whole.Players, whole.AverageDamage, whole.MaxDamage));
        Assert.Equal(((int?)null, (int?)null, 300.0, (int?)null, true), (own.Hits, own.Players, own.AverageDamage, own.MaxDamage, own.TopHits is null));
    }

    [Fact]
    public void ALoopRowCarriesOutcomesBombsMembersHpAndTimes()
    {
        Hit Magnus(string player, GuildRaidEncounterType type, int index) =>
            new(player, type == GuildRaidEncounterType.Boss ? "guildBossAvatarMagnus" : "primeLeft", GuildRaidDifficulty.Legendary, 1_000_000)
            {
                Set = 2,
                EncounterType = type,
                EncounterIndex = index,
                MaximumHp = 37_500_000,
            };
        var attacks = new[]
        {
            Attack(Magnus("A", GuildRaidEncounterType.SideBoss, 1) with { RemainingHp = 4_000_000 }, 0),
            Attack(Magnus("A", GuildRaidEncounterType.SideBoss, 1) with { RemainingHp = 0 }, 1),
            Attack(Magnus("B", GuildRaidEncounterType.Boss, 0) with { DamageType = GuildRaidDamageType.Bomb, RemainingHp = 30_100_000 }, 2),
            Attack(Magnus("C", GuildRaidEncounterType.Boss, 0) with { RemainingHp = 21_400_000 }, 3),
        };

        var row = Assert.Single(GuildRaidSummaryCalculator.Loops(attacks));

        Assert.Equal((1, 2, 0), (row.BossHits, row.LeftPrimeHits, row.RightPrimeHits));
        Assert.Equal(
            (GuildRaidLoopOutcome.Alive, GuildRaidLoopOutcome.Killed, GuildRaidLoopOutcome.Skipped),
            (row.BossOutcome, row.LeftPrimeOutcome, row.RightPrimeOutcome));
        Assert.Equal((1, 3, (int?)21_400_000, (int?)37_500_000), (row.Bombs, row.Members, row.BossRemainingHp, row.BossMaximumHp));
        Assert.Equal((attacks[0].CompletedAt, attacks[3].CompletedAt), (row.FirstHitAt, row.LastHitAt));
    }

    [Fact]
    public void PrimesHitBeforeTheBossLeaveTheBossNotStarted()
    {
        var prime = Attack(new Hit("A", "primeRight", GuildRaidDifficulty.Mythic, 10)
        {
            EncounterType = GuildRaidEncounterType.SideBoss,
            EncounterIndex = 2,
        }, 0);

        var row = Assert.Single(GuildRaidSummaryCalculator.Loops([prime]));

        Assert.Equal(
            (GuildRaidLoopOutcome.NotStarted, GuildRaidLoopOutcome.NotStarted, GuildRaidLoopOutcome.Alive, (int?)null, (string?)null),
            (row.BossOutcome, row.LeftPrimeOutcome, row.RightPrimeOutcome, row.BossMaximumHp, row.UnitSetId));
    }

    [Fact]
    public void AHitOnNoKnownEncounterMakesNoLoopRow()
    {
        var stray = Attack(new Hit("A", "stray", GuildRaidDifficulty.Legendary, 10)
        {
            Set = 3,
            EncounterType = GuildRaidEncounterType.SideBoss,
            EncounterIndex = 5,
        }, 0);
        var boss = Attack(new Hit("B", "boss", GuildRaidDifficulty.Legendary, 10) { Set = 1 }, 1);

        var loops = GuildRaidSummaryCalculator.Loops([stray, boss]);

        // The stray hit still marks the loop boundary (set 3, then set 1 starts loop 2), but has no row of its own.
        var row = Assert.Single(loops);
        Assert.Equal((2, 1, boss.CompletedAt), (row.Loop, row.Set, row.FirstHitAt));
    }

    [Fact]
    public void OwnOnlyGetsTheGuildsAveragesAndNoOtherGuildFigure()
    {
        var attacks = new[] { Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 10), 0), Attack(new Hit("B", "boss", GuildRaidDifficulty.Legendary, 30), 1) };
        var me = new GuildRaidPlayerRef(Guid.NewGuid(), "A", true, false);
        var other = new GuildRaidPlayerRef(Guid.NewGuid(), "B", false, false);
        var filter = new GuildRaidSummaryFilter(
            [new GuildRaidBossPick("boss", GuildRaidDifficulty.Legendary)], false,
            GuildRaidEncounterFilter.Boss, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude, []);
        var bossOf = GuildRaidBosses.BossOf(attacks, null);

        var sections = GuildRaidSummaryCalculator.Compute(
            attacks, attack => attack == attacks[0] ? me : other, GuildRaidAccess.Own, filter, bossOf);

        Assert.Equal((null, null, null), (sections.Totals, sections.Loops, sections.Comps));
        var enemy = Assert.Single(sections.Enemies!);
        Assert.Equal(20.0, enemy.AverageDamage, Tolerance);
        Assert.Equal(((int?)null, (int?)null, (int?)null, true),
            (enemy.Hits, enemy.Players, enemy.MaxDamage, enemy.TopHits is null));
        var row = Assert.Single(sections.Players!);
        Assert.Equal(0.5, row.Pi!.Value, Tolerance);

        var aggregates = GuildRaidSummaryCalculator.Compute(
            attacks, attack => attack == attacks[0] ? me : other, GuildRaidAccess.GuildAggregates, filter, bossOf);
        Assert.Null(aggregates.Players);
        Assert.All(aggregates.Enemies!.Single().TopHits!, hit => Assert.Null(hit.Player));
        Assert.Equal(40L, aggregates.Totals!.BattleDamage);
    }

    [Fact]
    public void TheGuildsPrivacySettingsDecideNamesAndTeamsBelowWholeGuild()
    {
        string[] common = ["c1", "c2", "c3", "c4", "c5"];
        string[] rare = ["r1", "r2", "r3", "r4", "r5"];
        var attacks = new[]
        {
            Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 30) { Heroes = common }, 0),
            Attack(new Hit("B", "boss", GuildRaidDifficulty.Legendary, 20) { Heroes = common }, 1),
            Attack(new Hit("C", "boss", GuildRaidDifficulty.Legendary, 10) { Heroes = rare }, 2),
        };
        var refs = attacks.ToDictionary(
            attack => attack, attack => new GuildRaidPlayerRef(Guid.NewGuid(), $"P{attack.DamageDealt}", false, false));
        var filter = new GuildRaidSummaryFilter(
            [new GuildRaidBossPick("boss", GuildRaidDifficulty.Legendary)], false,
            GuildRaidEncounterFilter.Boss, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude, []);
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        // Nobody here is the caller, so every hit is another player's.
        (bool Team, bool Name)[] TopHits(GuildRaidPrivacy? privacy, GuildRaidAccess access = GuildRaidAccess.OwnAndAggregates) =>
            [.. GuildRaidSummaryCalculator.Compute(attacks, attack => refs[attack], access, filter, bossOf, privacy)
                .Enemies!.Single().TopHits!.Select(hit => (hit.Units is not null, hit.Player is not null))];
        int Comps(GuildRaidPrivacy? privacy) =>
            GuildRaidSummaryCalculator.Compute(attacks, attack => refs[attack], GuildRaidAccess.GuildAggregates, filter, bossOf, privacy)
                .Comps!.Count;

        // The default: a team needs three players, and no names.
        Assert.Equal([(false, false), (false, false), (false, false)], TopHits(null));
        Assert.Equal(0, Comps(null));
        // Two players used the common team; names show.
        Assert.Equal([(true, true), (true, true), (false, true)], TopHits(new GuildRaidPrivacy(2, true)));
        Assert.Equal(1, Comps(new GuildRaidPrivacy(2, true)));
        // An unconfirmed claim (GuildAggregates) gets the teams but never the names.
        Assert.Equal([(true, false), (true, false), (false, false)],
            TopHits(new GuildRaidPrivacy(2, true), GuildRaidAccess.GuildAggregates));
        // 1 shows every team.
        Assert.Equal([(true, false), (true, false), (true, false)], TopHits(new GuildRaidPrivacy(1, false)));
        Assert.Equal(2, Comps(new GuildRaidPrivacy(1, false)));
    }

    [Fact]
    public void ExcludingAPlayerMovesTheGuildAverageAndPi()
    {
        var attacks = new[]
        {
            Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 120), 0),
            Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 80), 1),
            Attack(new Hit("B", "boss", GuildRaidDifficulty.Legendary, 100), 2),
            Attack(new Hit("C", "boss", GuildRaidDifficulty.Legendary, 40), 3),
        };
        string[] names = ["A", "A", "B", "C"];
        var refs = names.Distinct().ToDictionary(
            name => name, name => new GuildRaidPlayerRef(Guid.NewGuid(), name, false, false));
        GuildRaidPlayerRef PlayerOf(GuildRaidAttack attack) => refs[names[Array.IndexOf(attacks, attack)]];
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        var filter = new GuildRaidSummaryFilter(
            [new GuildRaidBossPick("boss", GuildRaidDifficulty.Legendary)], false,
            GuildRaidEncounterFilter.Boss, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude, []);
        double Pi(GuildRaidSummarySections sections, string name) =>
            sections.Players!.Single(row => row.Player.Label == name).Pi!.Value;

        var everyone = GuildRaidSummaryCalculator.Compute(attacks, PlayerOf, GuildRaidAccess.WholeGuild, filter, bossOf);
        Assert.Equal(85.0, everyone.Enemies!.Single().AverageDamage, Tolerance);
        Assert.Equal((120.0 / 85 + 80.0 / 85) / 2, Pi(everyone, "A"), Tolerance);

        var withoutC = GuildRaidSummaryCalculator.Compute(
            attacks, PlayerOf, GuildRaidAccess.WholeGuild, filter with { ExcludedPlayers = [refs["C"].PlayerId] }, bossOf);
        Assert.Equal(100.0, withoutC.Enemies!.Single().AverageDamage, Tolerance);
        Assert.Equal(1.0, Pi(withoutC, "A"), Tolerance);
        Assert.Equal(1.0, Pi(withoutC, "B"), Tolerance);
        Assert.DoesNotContain(withoutC.Players!, row => row.Player.Label == "C");
        Assert.Equal((3, 100.0), (withoutC.Overall!.Hits!.Value, withoutC.Overall.AverageDamage));
        // Season-wide sections ignore the exclusion.
        Assert.Equal((4, 340L), (withoutC.Totals!.BattleHits, withoutC.Totals.BattleDamage));

        // Excluding everyone leaves no filtered figures, without failing on the empty set.
        var nobody = GuildRaidSummaryCalculator.Compute(
            attacks, PlayerOf, GuildRaidAccess.WholeGuild,
            filter with { ExcludedPlayers = [.. refs.Values.Select(player => player.PlayerId)] }, bossOf);
        Assert.Null(nobody.Overall);
        Assert.Empty(nobody.Players!);
        Assert.Empty(nobody.Enemies!);
        Assert.Empty(nobody.Comps!);
        Assert.Equal((4, 340L), (nobody.Totals!.BattleHits, nobody.Totals.BattleDamage));
        Assert.Equivalent(everyone.Loops, nobody.Loops, strict: true);
    }

    [Fact]
    public void PlayerRowsCountBombsOnThePickedBossesAndEncounters()
    {
        Hit Bomb(string unitSetId, int set = 0, int encounterIndex = 0) =>
            new("A", unitSetId, GuildRaidDifficulty.Legendary, 5)
            {
                Set = set,
                DamageType = GuildRaidDamageType.Bomb,
                EncounterIndex = encounterIndex,
                EncounterType = encounterIndex == 0 ? GuildRaidEncounterType.Boss : GuildRaidEncounterType.SideBoss,
            };
        var attacks = new[]
        {
            Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 100), 0),
            Attack(new Hit("A", "boss", GuildRaidDifficulty.Legendary, 90), 1),
            Attack(Bomb("boss"), 2),
            Attack(Bomb("boss") with { RemainingHp = 0 }, 3),
            Attack(Bomb("prime", encounterIndex: 1), 4),
            // A bomb on a boss outside the pick.
            Attack(new Hit("A", "other", GuildRaidDifficulty.Legendary, 100) { Set = 1 }, 5),
            Attack(Bomb("other", set: 1), 6),
        };
        var me = new GuildRaidPlayerRef(Guid.NewGuid(), "A", true, false);
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        var filter = new GuildRaidSummaryFilter(
            [new GuildRaidBossPick("boss", GuildRaidDifficulty.Legendary)], false,
            GuildRaidEncounterFilter.All, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude, []);
        GuildRaidPlayerFigures Row(GuildRaidSummaryFilter applied) =>
            GuildRaidSummaryCalculator.Compute(attacks, _ => me, GuildRaidAccess.OwnAndAggregates, applied, bossOf).Players!.Single();

        Assert.Equal((2, 3), (Row(filter).Hits, Row(filter).Bombs));
        Assert.Equal(2, Row(filter with { Encounters = GuildRaidEncounterFilter.Boss }).Bombs);
    }

    public static TheoryData<string> Seasons() => [.. Fixtures().Select(row => row.Data), "generated"];

    /// <summary>A season summarised to rows reads the same figures as its hits (spec: guild-raid-season-history), under
    /// every encounters, damage and kills value, with and without an excluded player, at Whole guild and Own.</summary>
    [Theory]
    [MemberData(nameof(Seasons))]
    public void ASummarisedSeasonReadsTheSameFiguresAsItsHits(string name)
    {
        var hits = name == "generated"
            ? GeneratedHits()
            : JsonSerializer.Deserialize<Fixture>(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "GuildRaidSummary", name)), Json)!.Hits;
        var attacks = hits.Select((hit, index) => Attack(hit, index)).ToList();
        var refs = hits.Select(hit => hit.Player).Distinct().ToDictionary(
            player => player, player => new GuildRaidPlayerRef(Guid.NewGuid(), player, player == hits[0].Player, false));
        var byHash = refs.ToDictionary(pair => Convert.ToHexString(Enumerable.Repeat((byte)pair.Key[0], 32).ToArray()), pair => pair.Value);
        GuildRaidPlayerRef OfHash(TacticusUserIdHash hash) => byHash[Convert.ToHexString(hash.Value)];
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        var rows = GuildRaidSeasonSummaryBuilder.Build(attacks, bossOf);

        Assert.Equal(GuildRaidBosses.Available(attacks, bossOf), GuildRaidBosses.Available(rows));
        var automatic = GuildRaidBosses.Automatic(attacks, bossOf);
        Assert.Equal(automatic, GuildRaidBosses.Automatic(rows));

        var everyBoss = GuildRaidBosses.Available(attacks, bossOf)
            .Select(pair => new GuildRaidBossPick(pair.BossId, pair.Difficulty)).ToList();
        foreach (var bosses in new[] { automatic, everyBoss })
            foreach (var encounters in Enum.GetValues<GuildRaidEncounterFilter>())
                foreach (var damage in Enum.GetValues<GuildRaidDamageFilter>())
                    foreach (var kills in Enum.GetValues<GuildRaidKillsFilter>())
                        foreach (var excluded in new[] { Array.Empty<Guid>(), [refs.Values.Last().PlayerId] })
                            foreach (var access in new[] { GuildRaidAccess.WholeGuild, GuildRaidAccess.Own })
                            {
                                var filter = new GuildRaidSummaryFilter(bosses, false, encounters, damage, kills, excluded);
                                var full = GuildRaidSummaryCalculator.Compute(attacks, attack => OfHash(attack.TacticusUserIdHash), access, filter, bossOf);
                                var summary = GuildRaidSummaryCalculator.Compute(
                                    rows, row => OfHash(row.TacticusUserIdHash), access, filter, GuildRaidSeasonSummaryBuilder.Loops(attacks));
                                AssertSameFigures(full, summary, access == GuildRaidAccess.WholeGuild);
                            }
    }

    [Fact]
    public void PiIsTheMeanOfThePerHitRatios()
    {
        var hits = GeneratedHits().Where(hit => hit.DamageType == GuildRaidDamageType.Battle && hit.RemainingHp != 0).ToList();
        var attacks = hits.Select((hit, index) => Attack(hit, index)).ToList();
        var refs = hits.Select(hit => hit.Player).Distinct()
            .ToDictionary(player => player, player => new GuildRaidPlayerRef(Guid.NewGuid(), player, false, false));
        var playerOf = attacks.Zip(hits).ToDictionary(pair => pair.First, pair => refs[pair.Second.Player]);
        var bossOf = GuildRaidBosses.BossOf(attacks, null);
        var filter = new GuildRaidSummaryFilter(
            [.. GuildRaidBosses.Available(attacks, bossOf).Select(pair => new GuildRaidBossPick(pair.BossId, pair.Difficulty))],
            false, GuildRaidEncounterFilter.All, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude, []);

        var sections = GuildRaidSummaryCalculator.Compute(attacks, attack => playerOf[attack], GuildRaidAccess.WholeGuild, filter, bossOf);

        var averages = attacks.GroupBy(attack => (attack.Difficulty, attack.Set, attack.EncounterIndex))
            .ToDictionary(group => group.Key, group => group.Average(attack => (double)attack.DamageDealt));
        foreach (var row in sections.Players!)
        {
            var meanOfRatios = attacks.Where(attack => playerOf[attack] == row.Player)
                .Average(attack => attack.DamageDealt / averages[(attack.Difficulty, attack.Set, attack.EncounterIndex)]);
            Assert.Equal(meanOfRatios, row.Pi!.Value, 1e-9);
        }
    }

    /// <param name="everyPlayer">Whether <paramref name="full"/>'s players are every player, so their highest hits
    /// give the summary's top hits exactly.</param>
    private static void AssertSameFigures(GuildRaidSummarySections full, GuildRaidSummarySections summary, bool everyPlayer)
    {
        var players = everyPlayer ? full.Players : null;
        Assert.Equal(full.Totals, summary.Totals);
        Assert.Equal(full.Loops, summary.Loops);
        Assert.Equal(full.Comps is null, summary.Comps is null);
        static object Comp(GuildRaidCompSummary comp) => (comp.UnitSetId, comp.Difficulty, comp.Set, comp.EncounterIndex,
            string.Join('|', comp.Heroes), comp.MachineOfWar, comp.Hits, comp.Players, Math.Round(comp.AverageDamage, 6));
        Assert.Equal((full.Comps ?? []).Select(Comp), (summary.Comps ?? []).Select(Comp));
        AssertSameOverall(full.Overall, summary.Overall, players?.Select(player => (long)player.MaxDamage));
        Assert.Equal(full.Enemies!.Count, summary.Enemies!.Count);
        foreach (var (expected, actual) in full.Enemies.Zip(summary.Enemies))
        {
            Assert.Equal(
                (expected.UnitSetId, expected.Difficulty, expected.EncounterType, expected.BossId, expected.Set, expected.EncounterIndex, expected.Hits, expected.Players, expected.MaxDamage),
                (actual.UnitSetId, actual.Difficulty, actual.EncounterType, actual.BossId, actual.Set, actual.EncounterIndex, actual.Hits, actual.Players, actual.MaxDamage));
            Assert.Equal(expected.AverageDamage, actual.AverageDamage, 1e-9);
            AssertSameTopHits(expected.TopHits, actual.TopHits, players?
                .SelectMany(player => player.Enemies.Where(enemy =>
                    (enemy.UnitSetId, enemy.Difficulty, enemy.Set, enemy.EncounterIndex)
                    == (expected.UnitSetId, expected.Difficulty, expected.Set, expected.EncounterIndex)))
                .Select(enemy => (long)enemy.MaxDamage));
        }

        Assert.Equal(full.Players is null, summary.Players is null);
        // Zip stops at the shorter list: a missing or extra row must fail.
        Assert.Equal(full.Players?.Count, summary.Players?.Count);
        foreach (var (expected, actual) in (full.Players ?? []).Zip(summary.Players ?? []))
        {
            Assert.Equal(
                (expected.Player, expected.Hits, expected.Bombs, expected.Damage, expected.MaxDamage, expected.Enemies.Count),
                (actual.Player, actual.Hits, actual.Bombs, actual.Damage, actual.MaxDamage, actual.Enemies.Count));
            Assert.Equal(expected.AverageDamage, actual.AverageDamage, 1e-9);
            Assert.Equal(expected.Pi.HasValue, actual.Pi.HasValue);
            Assert.Equal(expected.Pi ?? 0, actual.Pi ?? 0, 1e-9);
            foreach (var (expectedEnemy, actualEnemy) in expected.Enemies.Zip(actual.Enemies))
            {
                Assert.Equal(
                    (expectedEnemy.UnitSetId, expectedEnemy.Difficulty, expectedEnemy.Set, expectedEnemy.EncounterIndex, expectedEnemy.Hits, expectedEnemy.MaxDamage),
                    (actualEnemy.UnitSetId, actualEnemy.Difficulty, actualEnemy.Set, actualEnemy.EncounterIndex, actualEnemy.Hits, actualEnemy.MaxDamage));
                Assert.Equal(expectedEnemy.AverageDamage, actualEnemy.AverageDamage, 1e-9);
                Assert.Equal(expectedEnemy.Pi ?? 0, actualEnemy.Pi ?? 0, 1e-9);
            }
        }
    }

    private static void AssertSameOverall(GuildRaidOverall? expected, GuildRaidOverall? actual, IEnumerable<long>? bests)
    {
        Assert.Equal(expected is null, actual is null);
        if (expected is null || actual is null)
        {
            return;
        }

        Assert.Equal((expected.Hits, expected.Players, expected.MaxDamage), (actual.Hits, actual.Players, actual.MaxDamage));
        Assert.Equal(expected.AverageDamage, actual.AverageDamage, 1e-9);
        AssertSameTopHits(expected.TopHits, actual.TopHits, bests);
    }

    /// <summary>From rows, each player's highest hit with its team: the hits' top hits, one per player. With
    /// <paramref name="bests"/>, every player's highest hit, the summary's top hits are exactly the highest of them,
    /// built before the limit rather than from the hits' already cut list.</summary>
    private static void AssertSameTopHits(
        IReadOnlyList<GuildRaidTopHit>? expected, IReadOnlyList<GuildRaidTopHit>? actual, IEnumerable<long>? bests)
    {
        Assert.Equal(expected is null, actual is null);
        if (expected is null || actual is null)
        {
            return;
        }

        Assert.Equal(actual.Count, actual.Select(hit => hit.Player?.PlayerId).Distinct().Count());
        Assert.Equal(expected[0].Damage, actual[0].Damage);
        Assert.Equal(
            expected[0].Units?.Select(unit => unit.UnitId),
            actual[0].Units?.Select(unit => unit.UnitId));
        var bestPerPlayer = expected.GroupBy(hit => hit.Player?.PlayerId).Select(group => group.First().Damage).ToList();
        Assert.Equal(bestPerPlayer, actual.Take(bestPerPlayer.Count).Select(hit => hit.Damage));
        if (bests is not null)
        {
            Assert.Equal(
                bests.Where(best => best > 0).OrderDescending().Take(GuildRaidSummaryCalculator.TopHitCount),
                actual.Select(hit => (long)hit.Damage));
        }
    }

    /// <summary>A seeded season: three players on two rarities, bosses and primes, battle and bomb hits, and kills.</summary>
    private static List<Hit> GeneratedHits()
    {
        var random = new Random(925);
        string[][] lineups = [["h1", "h2", "h3", "h4", "h5"], ["h1", "h2", "h3", "h4", "h6"], ["h7", "h8", "h9", "h10", "h11"]];
        var hits = new List<Hit>();
        foreach (var difficulty in new[] { GuildRaidDifficulty.Legendary, GuildRaidDifficulty.Mythic })
            foreach (var set in Enumerable.Range(0, 3))
                foreach (var encounterIndex in Enumerable.Range(0, 3))
                    foreach (var player in new[] { "A", "B", "C" })
                        foreach (var _ in Enumerable.Range(0, random.Next(0, 4)))
                        {
                            hits.Add(new Hit(
                                player,
                                encounterIndex == 0 ? $"boss-{difficulty}-{set}" : $"prime-{encounterIndex}",
                                difficulty,
                                random.Next(1, 3_000_000))
                            {
                                Set = set,
                                EncounterIndex = encounterIndex,
                                EncounterType = encounterIndex == 0 ? GuildRaidEncounterType.Boss : GuildRaidEncounterType.SideBoss,
                                DamageType = random.Next(5) == 0 ? GuildRaidDamageType.Bomb : GuildRaidDamageType.Battle,
                                RemainingHp = random.Next(6) == 0 ? 0 : 1,
                                Heroes = lineups[random.Next(lineups.Length)],
                            });
                        }

        return hits;
    }

    private static GuildRaidAttack Attack(Hit hit, int index)
    {
        var attack = new GuildRaidAttack
        {
            Id = GuildRaidAttackId.From(Guid.NewGuid()),
            ContentHash = $"{index:D64}",
            TacticusUserIdHash = TacticusUserIdHash.From(Enumerable.Repeat((byte)hit.Player[0], 32).ToArray()),
            Tier = 3,
            Set = hit.Set,
            EncounterIndex = hit.EncounterIndex,
            RemainingHp = hit.RemainingHp,
            MaximumHp = hit.MaximumHp,
            EncounterType = hit.EncounterType,
            UnitSetId = hit.UnitSetId,
            Difficulty = hit.Difficulty,
            DamageDealt = hit.Damage,
            DamageType = hit.DamageType,
            CompletedAt = DateTimeOffset.UnixEpoch.AddMinutes(index),
        };
        foreach (var (unit, position) in (hit.Heroes ?? ["h1", "h2", "h3", "h4", "h5"]).Select((unit, position) => (unit, position)))
        {
            attack.Units.Add(new GuildRaidAttackUnit { UnitId = unit, Kind = GuildRaidAttackUnitKind.Hero, Position = position, Power = 1 });
        }

        return attack;
    }

    private sealed record Hit(string Player, string UnitSetId, GuildRaidDifficulty Difficulty, int Damage)
    {
        public int Set { get; init; }

        public GuildRaidEncounterType EncounterType { get; init; } = GuildRaidEncounterType.Boss;

        public int EncounterIndex { get; init; }

        public GuildRaidDamageType DamageType { get; init; } = GuildRaidDamageType.Battle;

        public int RemainingHp { get; init; } = 1;

        public int MaximumHp { get; init; } = 1_000_000;

        public string[]? Heroes { get; init; }
    }

    private sealed record Fixture(
        string Description, GuildRaidAccess Access, string Caller, GuildRaidSummaryFilter Filter, List<Hit> Hits, Expected Expected);

    private sealed record Expected(List<ExpectedEnemy>? Enemies, List<ExpectedComp>? Comps, List<ExpectedPlayer>? Players);

    private sealed record ExpectedEnemy(
        string UnitSetId, GuildRaidDifficulty Difficulty, int Hits, int Players, double AverageDamage, int MaxDamage,
        List<ExpectedTopHit>? TopHits);

    private sealed record ExpectedTopHit(int Damage, string? Player, bool HasUnits);

    private sealed record ExpectedComp(
        string UnitSetId, GuildRaidDifficulty Difficulty, List<string> Heroes, int Players, int Hits, double AverageDamage);

    private sealed record ExpectedPlayer(string Player, int Hits, long Damage, double Pi);
}
