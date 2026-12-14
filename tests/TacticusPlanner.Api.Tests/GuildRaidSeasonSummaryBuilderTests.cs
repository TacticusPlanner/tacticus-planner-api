using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Tests;

/// <summary>Summary rows (spec: guild-raid-season-history, "A summary keeps what the season's figures need").</summary>
public sealed class GuildRaidSeasonSummaryBuilderTests
{
    private const string Mortarion = "guildBossAvatarMortarion";

    [Fact]
    public void SummarisingKeepsTheCounts()
    {
        var attacks = new[]
        {
            Hit('A', 120),
            Hit('A', 80),
            Hit('A', 300, remainingHp: 0),
        };

        var rows = GuildRaidSeasonSummaryBuilder.Build(attacks, GuildRaidBosses.BossOf(attacks, null))
            .OrderBy(row => row.IsKill).ToList();

        Assert.Equal(
            [(false, 2, 200L, 120), (true, 1, 300L, 300)],
            rows.Select(row => (row.IsKill, row.Hits, row.Damage, row.MaxDamage)));
        Assert.All(rows, row => Assert.Equal(
            (GuildRaidDifficulty.Legendary, 2, 0, GuildRaidEncounterType.Boss, Mortarion, Mortarion, GuildRaidDamageType.Battle),
            (row.Difficulty, row.Set, row.EncounterIndex, row.EncounterType, row.UnitSetId, row.BossId, row.DamageType)));
    }

    [Fact]
    public void SummarisingKeepsEachTeam()
    {
        var best = WithTeam(Hit('A', 120), "h2", "h1");
        var attacks = new[] { WithTeam(Hit('A', 90), "h1", "h2"), best, WithTeam(Hit('A', 80), "h3", "h1") };

        var rows = GuildRaidSeasonSummaryBuilder.Build(attacks, GuildRaidBosses.BossOf(attacks, null))
            .OrderByDescending(row => row.Hits).ToList();

        // Slot order doesn't split a team; each row keeps its highest hit's units, in slot order.
        Assert.Equal(
            [("h0:1:h2,h1:1:h1", 2, 210L, 120), ("h0:1:h3,h1:1:h1", 1, 80L, 80)],
            rows.Select(row => (row.BestTeam, row.Hits, row.Damage, row.MaxDamage)));
    }

    [Fact]
    public void ATeamCodeReadsBackItsUnits()
    {
        GuildRaidAttackUnit[] units =
        [
            new() { UnitId = "ultraLandRaider", Kind = GuildRaidAttackUnitKind.MachineOfWar, Position = 0, Power = 5_000 },
            new() { UnitId = "ultraCalgar", Kind = GuildRaidAttackUnitKind.Hero, Position = 1, Power = 125_000 },
            new() { UnitId = "ultraTitus", Kind = GuildRaidAttackUnitKind.Hero, Position = 0, Power = 120_000 },
        ];

        var code = GuildRaidTeamCode.Encode(units);

        Assert.Equal("h0:120000:ultraTitus,h1:125000:ultraCalgar,m0:5000:ultraLandRaider", code);
        Assert.Equal(
            units.OrderBy(unit => unit.Kind).ThenBy(unit => unit.Position).Select(unit => (unit.UnitId, unit.Kind, unit.Position, unit.Power)),
            GuildRaidTeamCode.Decode(code).Select(unit => (unit.UnitId, unit.Kind, unit.Position, unit.Power)));
        Assert.Empty(GuildRaidTeamCode.Decode(GuildRaidTeamCode.Encode([])));
    }

    [Fact]
    public void TeamsWhoseIdsHoldTheSeparatorKeepTheirOwnRows()
    {
        // Unescaped, both teams read "a|b|c|" and would share one row.
        GuildRaidAttackUnit Hero(string id, int position) =>
            new() { UnitId = id, Kind = GuildRaidAttackUnitKind.Hero, Position = position, Power = 1 };
        Assert.NotEqual(
            GuildRaidSummaryCalculator.Lineup([Hero("a|b", 0), Hero("c", 1)]),
            GuildRaidSummaryCalculator.Lineup([Hero("a", 0), Hero("b|c", 1)]));
        // Slot order still does not matter.
        Assert.Equal(
            GuildRaidSummaryCalculator.Lineup([Hero("a|b", 0), Hero("c", 1)]),
            GuildRaidSummaryCalculator.Lineup([Hero("c", 0), Hero("a|b", 1)]));
    }

    [Theory]
    [InlineData("hero,with,commas")]
    [InlineData("50%off")]
    [InlineData("a%2Cb")]
    [InlineData("colon:id")]
    [InlineData("")]
    public void ATeamCodeReadsBackAnyUnitId(string unitId)
    {
        GuildRaidAttackUnit[] units =
        [
            new() { UnitId = unitId, Kind = GuildRaidAttackUnitKind.Hero, Position = 0, Power = 100 },
            new() { UnitId = "ultraLandRaider", Kind = GuildRaidAttackUnitKind.MachineOfWar, Position = 0, Power = 50 },
        ];

        Assert.Equal(
            [(unitId, GuildRaidAttackUnitKind.Hero), ("ultraLandRaider", GuildRaidAttackUnitKind.MachineOfWar)],
            GuildRaidTeamCode.Decode(GuildRaidTeamCode.Encode(units)).Select(unit => (unit.UnitId, unit.Kind)));
    }

    [Fact]
    public void TheKeptLoopsAreTheHitsLoops()
    {
        var attacks = new[] { Hit('A', 400_000), Hit('B', 600_000, remainingHp: 0) };
        attacks[1].CompletedAt = DateTimeOffset.UnixEpoch.AddHours(1);

        var loop = Assert.Single(GuildRaidSeasonSummaryBuilder.Loops(attacks));

        Assert.Equal(
            (1, 2, GuildRaidLoopOutcome.Killed, 2, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1)),
            (loop.Loop, loop.BossHits, loop.BossOutcome, loop.Members, loop.FirstHitAt, loop.LastHitAt));
    }

    [Fact]
    public void ARowPerPlayerEnemyPositionDamageTypeAndKill()
    {
        var attacks = new[]
        {
            Hit('A', 100),
            Hit('B', 100),
            Hit('A', 50, damageType: GuildRaidDamageType.Bomb),
            Hit('A', 70, encounterIndex: 1),
            Hit('A', 70, encounterIndex: 2),
            Hit('A', 90, set: 3),
            Hit('A', 90, difficulty: GuildRaidDifficulty.Mythic),
        };

        var rows = GuildRaidSeasonSummaryBuilder.Build(attacks, GuildRaidBosses.BossOf(attacks, null));

        Assert.Equal(attacks.Length, rows.Count);
        Assert.Equal(attacks.Length, rows.Sum(row => row.Hits));
        Assert.Equal(attacks.Sum(attack => (long)attack.DamageDealt), rows.Sum(row => row.Damage));
        // A prime's boss is the main boss hit on its rarity and set.
        Assert.All(rows.Where(row => row.EncounterIndex > 0), row => Assert.Equal(Mortarion, row.BossId));
    }

    [Fact]
    public void ARowCarriesThePlayersHashAndSuffix()
    {
        var older = Hit('A', 100);
        older.TacticusUserIdSuffix = null;
        var attacks = new[] { older, Hit('A', 200) };

        var row = Assert.Single(GuildRaidSeasonSummaryBuilder.Build(attacks, GuildRaidBosses.BossOf(attacks, null)));

        Assert.Equal(attacks[1].TacticusUserIdHash.Value, row.TacticusUserIdHash.Value);
        Assert.Equal("3bc4", row.TacticusUserIdSuffix);
    }

    [Fact]
    public void AnEncounterWithNoKnownBossHasNone()
    {
        var attacks = new[] { Hit('A', 70, encounterIndex: 1) };

        Assert.Null(Assert.Single(GuildRaidSeasonSummaryBuilder.Build(attacks, GuildRaidBosses.BossOf(attacks, null))).BossId);
    }

    private static GuildRaidAttack WithTeam(GuildRaidAttack attack, params string[] heroes)
    {
        foreach (var (unit, position) in heroes.Select((unit, position) => (unit, position)))
        {
            attack.Units.Add(new GuildRaidAttackUnit { UnitId = unit, Kind = GuildRaidAttackUnitKind.Hero, Position = position, Power = 1 });
        }

        return attack;
    }

    private static GuildRaidAttack Hit(
        char player,
        int damage,
        int remainingHp = 1,
        int set = 2,
        int encounterIndex = 0,
        GuildRaidDifficulty difficulty = GuildRaidDifficulty.Legendary,
        GuildRaidDamageType damageType = GuildRaidDamageType.Battle) => new()
        {
            Id = GuildRaidAttackId.From(Guid.NewGuid()),
            ContentHash = Guid.NewGuid().ToString("N"),
            TacticusUserIdHash = TacticusUserIdHash.From(Enumerable.Repeat((byte)player, 32).ToArray()),
            TacticusUserIdSuffix = "3bc4",
            Set = set,
            EncounterIndex = encounterIndex,
            EncounterType = encounterIndex == 0 ? GuildRaidEncounterType.Boss : GuildRaidEncounterType.SideBoss,
            UnitSetId = encounterIndex == 0 ? Mortarion : $"prime{encounterIndex}",
            Difficulty = difficulty,
            DamageDealt = damage,
            DamageType = damageType,
            RemainingHp = remainingHp,
            MaximumHp = 1_000_000,
            CompletedAt = DateTimeOffset.UnixEpoch,
        };
}
