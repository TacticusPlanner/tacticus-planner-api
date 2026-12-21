using TacticusPlanner.GameCatalog.Denormalization;
using TacticusPlanner.GameCatalog.Models;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class BattleBoardsDenormalizerTests
{
    private static readonly GameCatalogCompilation Compiled = GameCatalogCompiler.Compile();

    private static GameCatalogBattleBoard Shipped(string id) => Compiled.BattleBoardViews.Single(board => board.Id == id);

    [Fact]
    public void BoardsAreOrderedByIdAndServedOnce()
    {
        var ids = Compiled.BattleBoardViews.Select(board => board.Id).ToArray();

        Assert.Equal(ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), ids);
        Assert.Contains("LE1_21", ids); // a Guild War map-pool board and a Legendary Event board
    }

    [Fact]
    public void EveryServedBattlesBoardAndSpawnSetResolve()
    {
        var boards = Compiled.BattleBoardViews.ToDictionary(board => board.Id, StringComparer.Ordinal);
        var uses = GameCatalogDenormalizer.CollectBattleBoardUses(
            Compiled.CampaignBattleViews,
            Compiled.LreBattleViews,
            Compiled.QuestEventViews,
            Compiled.IncursionViews,
            Compiled.RaidBossesView,
            Compiled.GuildWarViews);

        // An Android (apk) datamine keeps the last PC build's boards, so a new battle may use a spawn set they don't have yet.
        var lastSet = (BattleBoardUse use) => GameCatalogSourceRelease.BoardsMayLag ? int.MaxValue : boards[use.BoardId].SpawnPointSets.Count - 1;
        Assert.All(uses, use => Assert.InRange(use.SpawnPointsSet, 0, lastSet(use)));
        Assert.Equal(
            uses.Select(use => use.BoardId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            boards.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ABoardMatchesItsGuildWarGrid()
    {
        var board = Shipped("PVP_desert_10");
        var map = Compiled.GuildWarViews.SelectMany(season => season.Maps).First(map => map.BoardId == "PVP_desert_10");

        Assert.Equal((7, 10, 13, 15, 3, 2), (board.Columns, board.Rows, board.VisualColumns, board.VisualRows, board.VisualFirstColumn, board.VisualFirstRow));
        Assert.Equal(new GameCatalogBattleBoardTile(0, 0, "Block", 2, true), board.Tiles[0]);
        Assert.Equal(
            map.Board.Tiles.Select(tile => (tile.Column, tile.Row, tile.Terrain, tile.Elevation, tile.Blocked)),
            board.Tiles.Select(tile => (tile.Column, tile.Row, tile.Terrain, tile.Elevation, tile.Blocked)));
        var set = board.SpawnPointSets[map.SpawnPointsSet];
        Assert.Equal(
            map.Board.AttackerSpawns.Select(cell => (cell.Column, cell.Row)),
            set.Where(spawn => spawn.Team == 0).Select(spawn => (spawn.Column, spawn.Row)));
        Assert.Equal(
            map.Board.DefenderSpawns.Select(cell => (cell.Column, cell.Row)),
            set.Where(spawn => spawn.Team == 1).Select(spawn => (spawn.Column, spawn.Row)));
    }

    [Fact]
    public void BoardsNoServedBattleUsesAreNotServed()
    {
        var ids = Compiled.BattleBoardViews.Select(board => board.Id).ToHashSet(StringComparer.Ordinal);

        Assert.DoesNotContain("Board_PVP_Test", ids);
        Assert.DoesNotContain("Test_Chris", ids);
    }

    [Fact]
    public void EveryBattleKindServesItsSpawnSet()
    {
        // Raw SpawnPointsSet (spawnPointsSet in guild raid configs), 0 when absent.
        var incursion = Compiled.IncursionViews.SelectMany(incursion => incursion.Tiers).SelectMany(tier => tier.Battles)
            .First(battle => battle.BoardId == "C5_03");
        Assert.Equal(9, incursion.SpawnPointsSet);

        var indomitus24 = Compiled.CampaignBattleViews.Single(battle => battle.Id == "I24");
        Assert.Equal(("C1_23", 1), (indomitus24.BoardId, indomitus24.SpawnPointsSet));

        var raid = Compiled.RaidBossesView.Seasons.Values.SelectMany(season => season.Tiers).SelectMany(tier => tier.Sets)
            .SelectMany(set => set.Encounters).First(encounter => encounter.BoardId == "GB_03");
        Assert.Equal(1, raid.SpawnPointsSet);

        Assert.Contains(Compiled.LreBattleViews, battle => battle.MapId == "LE1_30" && battle.SpawnPointsSet == 2);
        Assert.Contains(Compiled.LreBattleViews, battle => battle.MapId == "LE1_01" && battle.SpawnPointsSet == 0);
    }

    [Fact]
    public void TheAllowlistNamesExactlyTheServedBoards()
    {
        var listed = File.ReadAllLines(Path.Join(DatamineSourceTests.ShippedDatamineDir(), "files.txt"))
            .Select(line => line.Split('#')[0].Trim())
            .Where(path => path.StartsWith("boards/", StringComparison.Ordinal))
            .Select(path => path["boards/".Length..^".json".Length])
            .ToArray();
        var served = Compiled.BattleBoardViews.Select(board => board.Id).ToArray();

        Assert.Empty(listed.Except(served, StringComparer.Ordinal)); // listed, but no served battle uses it
        Assert.Empty(served.Except(listed, StringComparer.Ordinal));
    }

    [Fact]
    public void AllSpawnSetsAreServedWithTheirTeams()
    {
        var board = GameCatalogDenormalizer.BuildBattleBoards(
            [new BattleBoardUse("quest-events", "q battle 1", "C1_01", 1)],
            _ => Board("C1_01", sets: 2)).Single();

        Assert.Equal(2, board.SpawnPointSets.Count);
        Assert.Equal([new(0, 0, 0), new(1, 0, 1), new(1, 0, 3)], board.SpawnPointSets[1].ToArray<GameCatalogBattleBoardSpawn>());
        Assert.Empty(board.BossPlatforms!);
    }

    [Theory]
    [InlineData("C1_01", 2, "C1_01", "uses spawnPointsSet 2, not one of its 1 spawn point sets")]
    [InlineData("C1_01", 0, "C1_02", "the file is board 'C1_02'")]
    [InlineData("C1_01", 0, "off-grid", "spawn point (0, 5) is off the grid")]
    public void ABoardThatDoesNotHoldFailsTheBuild(string boardId, int spawnPointsSet, string file, string message)
    {
        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.BuildBattleBoards(
            [new BattleBoardUse("incursions", "mow tier 1 battle 1", boardId, spawnPointsSet)],
            _ => file == "off-grid" ? Board("C1_01", offGrid: true) : Board(file)));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        Assert.Contains("battle-boards", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASpawnSetPastTheBoardIsAllowedOnlyWhileBoardsMayLag()
    {
        var board = GameCatalogDenormalizer.BuildBattleBoards(
            [new BattleBoardUse("quest-events", "q battle 1", "C1_01", 1)],
            _ => Board("C1_01"),
            boardsMayLag: true).Single();

        Assert.Single(board.SpawnPointSets);
    }

    [Fact]
    public void ABoardThatIsNotPulledNamesTheBattle()
    {
        var error = Assert.Throws<InvalidOperationException>(() => GameCatalogDenormalizer.BuildBattleBoards(
            [new BattleBoardUse("quest-events", "astarCyrus battle 4", "C9_01", 0)],
            id => throw new InvalidOperationException($"Datamine file 'raw/boards/{id}.json' is not embedded.")));

        Assert.Contains("board 'C9_01' (used by quest-events 'astarCyrus battle 4')", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALegendaryEventBoardServesItsWaveSpawnPoints()
    {
        var set = Shipped("LE1_01").SpawnPointSets[0];

        Assert.Equal(5, set.Count(spawn => spawn.Team == 0 && !spawn.Wave));
        Assert.Equal(2, set.Count(spawn => spawn.Team == 1 && spawn.Wave));
        Assert.Equal(7, set.Count);
    }

    [Fact]
    public void PrePlacedEnemyHexesAreNotWaveSpawnPoints()
    {
        Assert.All(Shipped("C2_01").SpawnPointSets[1], spawn => Assert.False(spawn.Wave));
    }

    [Fact]
    public void SpaceHulkEnemiesArePrePlacedAndSpareHexesAreSecondary()
    {
        var sets = Shipped("C6_04").SpawnPointSets;
        Assert.All(sets.SelectMany(set => set), spawn => Assert.False(spawn.Wave));
        // Death Guard 4 Extremis: 11 enemies on the 11 primary hexes; the 9 secondary ones start empty.
        Assert.Equal(11, sets[2].Count(spawn => spawn.Team != 0 && !spawn.Secondary));
        Assert.Equal(9, sets[2].Count(spawn => spawn.Secondary));
    }

    [Fact]
    public void SpaceHulkBoardsServeTheirDoorsAndTheirTriggers()
    {
        var door = Assert.Single(Shipped("C6_02").Doors!);
        Assert.Equal((3, 4), (door.Column, door.Row));
        Assert.Equal([new(3, 3), new(3, 5)], door.Triggers.ToArray<GameCatalogBattleBoardHex>());

        Assert.Equal(3, Shipped("C6_09").Doors!.Count);
        Assert.Empty(Shipped("C2_01").Doors!);
    }

    [Fact]
    public void GuildRaidBoardsServeTheirBossPlatforms()
    {
        var tervigon = Shipped("GB_01").BossPlatforms!;
        Assert.Equal(2, tervigon.Count);
        Assert.All(tervigon, platform => Assert.True(platform.Initial && platform.Size == 3 && platform.Hexes.Count == 3));
        Assert.Equal([new(2, 7), new(2, 8), new(1, 8)], tervigon[0].Hexes.ToArray<GameCatalogBattleBoardHex>());

        Assert.Equal(7, Assert.Single(Shipped("GB_Khaine_02").BossPlatforms!).Size);
        Assert.Empty(Shipped("C2_01").BossPlatforms!);
    }

    [Fact]
    public void CampaignBattlesServeTheirEnemyTeamsInOrder()
    {
        var octarius45 = Compiled.CampaignBattleViews.Single(battle => battle.CampaignGroupId == "campaign3" && battle.Type == "Standard" && battle.NodeNumber == 45);
        Assert.Equal([10, 3], octarius45.EnemyLineup!.Select(team => team.Count));
        Assert.Equal("templBossAncientCamp", octarius45.EnemyLineup![0][0]!.Id);
        Assert.Equal(["tyranNpc3Termagant", "tyranNpc2RipperSwarm", "tyranNpc2RipperSwarm"], octarius45.EnemyLineup![1].Select(enemy => enemy!.Id));

        var cadia9 = Compiled.CampaignBattleViews.Single(battle => battle.CampaignGroupId == "campaign2" && battle.Type == "Standard" && battle.NodeNumber == 9);
        var team = Assert.Single(cadia9.EnemyLineup!);
        Assert.Equal(
            [.. Enumerable.Repeat("astraNpc2Lascannon", 3), .. Enumerable.Repeat("astraNpc1Guardsman", 9)],
            team.Select(enemy => enemy!.Id));
        var lascannon = cadia9.DetailedEnemyTypes.Single(enemy => enemy.Id == "astraNpc2Lascannon");
        Assert.Equal(lascannon.ServedIndex + 1, team[0]!.LadderIndex);
    }

    [Fact]
    public void QuestAndIncursionBattlesServeTheirEnemiesOneByOne()
    {
        Assert.All(
            Compiled.QuestEventViews.SelectMany(quest => quest.Battles),
            battle => Assert.Equal(battle.Enemies.Sum(enemy => enemy.Count), Assert.Single(battle.EnemyLineup!).Count));
        Assert.All(
            Compiled.IncursionViews.SelectMany(incursion => incursion.Tiers).SelectMany(tier => tier.Battles),
            battle =>
            {
                var team = Assert.Single(battle.EnemyLineup!);
                Assert.Equal(battle.Enemies.Sum(enemy => enemy.Count), team.Count);
                Assert.Equal(battle.Enemies[0].NpcId, team[0]!.Id);
                Assert.Equal(battle.Enemies[0].Level, team[0]!.LadderIndex);
            });
    }

    // A 1 x 4 board on a 3 x 6 visual board; each spawn set puts team 0 on (0, 0) and team 1 on (0, 1) and (0, 3).
    private static DatamineBoard Board(string id, int sets = 1, bool offGrid = false) => new(
        new DatamineBoardConfiguration(
            id,
            1,
            4,
            [new DatamineBoardColumn([.. Enumerable.Repeat(new DatamineBoardTile("Grass", 2, 0), 4)])],
            [
                .. Enumerable.Range(0, sets).Select(_ => new DatamineBoardSpawnPointSet(
                [
                    new DatamineBoardSpawnPointGroup(0, [new DatamineBoardSpawnPoint(0, 0)]),
                    new DatamineBoardSpawnPointGroup(1, [new DatamineBoardSpawnPoint(0, 1), new DatamineBoardSpawnPoint(0, offGrid ? 5 : 3)]),
                ])),
            ]),
        new DatamineBoardVisual(3, 6, 1, 1));
}
