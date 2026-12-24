using TacticusPlanner.Domain.GuildWars;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameDomain;

namespace TacticusPlanner.Api.Tests;

/// <summary>
/// <see cref="GuildWarRules"/> for attacks a Link sync found (<c>link-sync</c>): how they are matched to the war's
/// attacks, which lineups may be empty, and which kills an earlier attack already made.
/// </summary>
public sealed class GuildWarFoundAttackTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly GuildWar war = GuildWar.Start(ProfileId.From(Guid.CreateVersion7()), "guildWarSeasonC", 5, Now);

    private GuildWarAttack Attack(
        string zoneId, int slot, string[] units, GuildWarAttackResult? result = GuildWarAttackResult.Won,
        string? sourceKey = null, int minutes = 0, int? row = null, int? column = null, GuildWarEnemy? enemy = null)
    {
        var attack = new GuildWarAttack
        {
            Id = GuildWarAttackId.From(Guid.CreateVersion7()),
            WarId = war.Id,
            ProfileId = war.ProfileId,
            AttackedAt = Now.AddMinutes(minutes),
            ZoneId = zoneId,
            Slot = slot,
            Row = row,
            Column = column,
            Result = result,
            SourceKey = sourceKey,
            Lineup = new GuildWarLineup
            {
                Characters = [.. units.Select(id => new GuildWarLineupUnit
                {
                    UnitId = id, Progression = UnitProgression.EpicRedOneStar, Rank = UnitRank.Gold1, XpLevel = 40,
                })],
            },
            Enemy = enemy,
        };
        war.Attacks.Add(attack);
        return attack;
    }

    private static GuildWarFoundAttack Found(
        string key, string zoneId, int slot, string[] units, GuildWarAttackResult result = GuildWarAttackResult.Won,
        int row = 2, int column = 1) =>
        new(key, zoneId, slot, row, column, result, units);

    private static GuildWarEnemy Defenders(params (string Id, GuildWarEnemyUnitState? State)[] units) => new()
    {
        Characters = [.. units.Select(unit => new GuildWarEnemyUnit { UnitId = unit.Id, State = unit.State })],
    };

    [Fact]
    public void TheSameKeyComesFirst()
    {
        var synced = Attack("Armoury", 3, ["ultraCalgar"], sourceKey: "slot:a");
        Attack("Armoury", 3, ["ultraTitus"]);

        var matches = GuildWarRules.MatchFound(war, [Found("slot:a", "Armoury", 3, ["ultraTitus"])]);

        Assert.Same(synced, matches[0]);
    }

    [Fact]
    public void ASharedUnitMatchesWhateverTheZoneCellOrResult()
    {
        var logged = Attack("Bunker1", 1, ["ultraCalgar"], GuildWarAttackResult.Lost, row: 4, column: 0);

        var matches = GuildWarRules.MatchFound(war, [Found("slot:a", "Armoury", 3, ["ultraTitus", "ultraCalgar"])]);

        Assert.Same(logged, matches[0]);
    }

    [Fact]
    public void UnitsAreMatchedForEveryFoundAttackBeforeAnySlot()
    {
        var titus = Attack("Armoury", 3, ["ultraTitus"]);

        var matches = GuildWarRules.MatchFound(war,
        [
            Found("slot:a", "Armoury", 3, []),
            Found("slot:b", "Armoury", 3, ["ultraTitus"]),
        ]);

        Assert.Null(matches[0]);
        Assert.Same(titus, matches[1]);
    }

    [Fact]
    public void TheSlotDecidesOnlyWhenOneLineupIsEmpty()
    {
        var logged = Attack("Armoury", 3, ["ultraTitus"]);

        Assert.Null(GuildWarRules.MatchFound(war, [Found("slot:a", "Armoury", 3, ["ultraCalgar"])])[0]);
        Assert.Same(logged, GuildWarRules.MatchFound(war, [Found("slot:a", "Armoury", 3, [])])[0]);
    }

    [Fact]
    public void TheSlotNeedsTheSameResultOrNoneAndAnAttackLoggedByHand()
    {
        Attack("Armoury", 3, [], sourceKey: "log:old");
        Attack("Armoury", 3, ["ultraTitus"], GuildWarAttackResult.Lost);
        var open = Attack("Armoury", 3, ["ultraDante"], result: null, minutes: 1);

        var matches = GuildWarRules.MatchFound(war, [Found("slot:a", "Armoury", 3, [])]);

        Assert.Same(open, matches[0]);
    }

    [Fact]
    public void EachAttackIsMatchedOnce()
    {
        var logged = Attack("Armoury", 3, ["ultraCalgar", "ultraTitus"]);

        var matches = GuildWarRules.MatchFound(war,
        [
            Found("slot:a", "Armoury", 3, ["ultraCalgar"]),
            Found("slot:b", "Armoury", 3, ["ultraTitus"]),
        ]);

        Assert.Equal([logged, null], matches);
    }

    [Fact]
    public void OnlyAFoundAttackMayHaveNoCharacters()
    {
        var empty = new GuildWarLineup();
        var logged = Attack("Armoury", 3, ["ultraCalgar"]);
        var synced = Attack("Armoury", 2, [], sourceKey: "slot:a");

        Assert.False(GuildWarRules.LineupFits(empty, null));
        Assert.False(GuildWarRules.LineupFits(empty, logged));
        Assert.True(GuildWarRules.LineupFits(empty, synced));
        Assert.True(GuildWarRules.LineupFits(logged.Lineup, null));
    }

    [Fact]
    public void KillsOfAnEarlierAttackOnTheSameSlotAreNotThisAttacksKills()
    {
        Attack("Armoury", 3, ["ultraTitus"], GuildWarAttackResult.Lost, minutes: 0, enemy: Defenders(
            ("eldarAunshi", GuildWarEnemyUnitState.Killed), ("eldarMauganra", GuildWarEnemyUnitState.Damaged)));
        Attack("Armoury", 2, ["ultraDante"], GuildWarAttackResult.Lost, minutes: 1, enemy: Defenders(
            ("eldarYarik", GuildWarEnemyUnitState.Killed)));
        var win = Attack("Armoury", 3, ["ultraCalgar"], minutes: 2, enemy: Defenders(
            ("eldarAunshi", GuildWarEnemyUnitState.Killed), ("eldarMauganra", GuildWarEnemyUnitState.Killed)));
        Attack("Armoury", 3, ["ultraTiberius"], minutes: 3, enemy: Defenders(("eldarMauganra", GuildWarEnemyUnitState.Killed)));

        Assert.Equal(["eldarAunshi"], GuildWarRules.KilledEarlier(war, win));
    }
}
