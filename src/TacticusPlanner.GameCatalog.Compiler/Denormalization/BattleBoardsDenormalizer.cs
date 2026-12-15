using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Denormalization;

/// <summary>A served battle that names a board: the dataset and battle (for error messages), the board and the
/// 0-based spawn point set it plays on.</summary>
internal sealed record BattleBoardUse(string Dataset, string Battle, string BoardId, int SpawnPointsSet);

internal static partial class GameCatalogDenormalizer
{
    /// <summary>
    /// Every board use of the finished battle views: campaign battles, Legendary Event battles (<c>mapId</c>), quest
    /// event battles, Incursion tier battles, raid encounters and Guild War map-pool maps, per the battle-boards-dataset
    /// spec.
    /// </summary>
    public static IReadOnlyList<BattleBoardUse> CollectBattleBoardUses(
        IReadOnlyList<GameCatalogCampaignBattleView> campaignBattles,
        IReadOnlyList<GameCatalogLreBattleView> lreBattles,
        IReadOnlyList<GameCatalogQuestEventView> questEvents,
        IReadOnlyList<GameCatalogIncursion> incursions,
        GameCatalogRaidBossesView raidBosses,
        IReadOnlyList<GameCatalogGuildWarSeason> guildWar) =>
    [
        .. campaignBattles.Select(battle => new BattleBoardUse(
            GameCatalogDatasets.CampaignBattles, battle.Id, battle.BoardId, battle.SpawnPointsSet)),
        .. lreBattles.Select(battle => new BattleBoardUse(
            GameCatalogDatasets.LreBattles, battle.Id, battle.MapId, battle.SpawnPointsSet)),
        .. questEvents.SelectMany(quest => quest.Battles.Select(battle => new BattleBoardUse(
            GameCatalogDatasets.QuestEvents, $"{quest.FeaturedCharacterId} battle {battle.Number}", battle.BoardId, battle.SpawnPointsSet))),
        .. incursions.SelectMany(incursion => incursion.Tiers.SelectMany(tier => tier.Battles.Select(battle =>
            new BattleBoardUse(
                GameCatalogDatasets.Incursions,
                $"{incursion.MowId} tier {tier.Index} battle {battle.Id}",
                battle.BoardId,
                battle.SpawnPointsSet)))),
        .. raidBosses.Seasons.Values.SelectMany(season => season.Tiers.SelectMany(tier => tier.Sets.SelectMany(set =>
            set.Encounters.Select(encounter => new BattleBoardUse(
                GameCatalogDatasets.RaidBosses,
                $"{season.SeasonConfigId} tier {tier.Tier} set {set.Set} encounter {encounter.EncounterIndex}",
                encounter.BoardId,
                encounter.SpawnPointsSet))))),
        .. guildWar.SelectMany(season => season.Maps.Select(map => new BattleBoardUse(
            GameCatalogDatasets.GuildWar, $"{season.Id} map {map.BoardId}", map.BoardId, map.SpawnPointsSet))),
    ];

    /// <summary>
    /// Builds one battle-boards record per distinct board of <paramref name="uses"/>, ordered by id, per the
    /// battle-boards-dataset spec. <paramref name="loadBoard"/> reads <c>boards/{boardId}.json</c> and throws when the
    /// board is not embedded. With <paramref name="boardsMayLag"/> (an Android datamine, whose boards are the last PC
    /// extraction) a battle may name a spawn point set its board doesn't have yet; the board is served as it is.
    /// </summary>
    /// <exception cref="InvalidOperationException">A board is not embedded or does not hold together, or a battle's
    /// spawn set is not one of its board's.</exception>
    public static IReadOnlyList<GameCatalogBattleBoard> BuildBattleBoards(
        IReadOnlyList<BattleBoardUse> uses, Func<string, DatamineBoard> loadBoard, bool boardsMayLag = false)
    {
        var boards = new List<GameCatalogBattleBoard>();
        foreach (var group in uses.GroupBy(use => use.BoardId, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var first = group.First();
            var where = $"board '{group.Key}' (used by {first.Dataset} '{first.Battle}')";
            if (string.IsNullOrEmpty(group.Key))
            {
                throw InvalidBattleBoards($"{first.Dataset} '{first.Battle}' names no board.");
            }

            DatamineBoard source;
            try
            {
                source = loadBoard(group.Key);
            }
            catch (InvalidOperationException error)
            {
                throw InvalidBattleBoards($"{where}: {error.Message}");
            }

            var board = ReadBattleBoard(group.Key, source, message => InvalidBattleBoards($"{where}: {message}"));
            foreach (var use in group)
            {
                if (use.SpawnPointsSet < 0 || (use.SpawnPointsSet >= board.SpawnPointSets.Count && !boardsMayLag))
                {
                    throw InvalidBattleBoards(
                        $"board '{use.BoardId}': {use.Dataset} '{use.Battle}' uses spawnPointsSet {use.SpawnPointsSet}, "
                        + $"not one of its {board.SpawnPointSets.Count} spawn point sets.");
                }
            }

            boards.Add(board);
        }

        return boards;
    }

    /// <summary>Reads a datamine board file into its served grid and every spawn point set.</summary>
    /// <exception cref="InvalidOperationException">The board does not hold together (see the spec's load failures).</exception>
    internal static GameCatalogBattleBoard ReadBattleBoard(
        string boardId, DatamineBoard source, Func<string, InvalidOperationException> invalid)
    {
        var board = source.Board ?? throw invalid("'board' is missing.");
        var visual = source.Visual ?? throw invalid("'visual' is missing.");
        if (board.Id != boardId)
        {
            throw invalid($"the file is board '{board.Id}'.");
        }

        var columns = board.Width is { } width and > 0 ? width : throw invalid("'Width' must be positive.");
        var rows = board.Height is { } height and > 0 ? height : throw invalid("'Height' must be positive.");
        var grid = board.Tiles ?? throw invalid("'Tiles' is missing.");
        if (grid.Count != columns || grid.Any(column => column.Tile?.Count != rows))
        {
            throw invalid($"'Tiles' is not {columns} columns of {rows} tiles.");
        }

        var visualColumns = visual.Width ?? throw invalid("visual 'Width' is missing.");
        var visualRows = visual.Height ?? throw invalid("visual 'Height' is missing.");
        var firstColumn = visual.PlayableMinCol ?? throw invalid("'PlayableMinCol' is missing.");
        var firstRow = visual.PlayableMinRow ?? throw invalid("'PlayableMinRow' is missing.");
        if (firstColumn < 0 || firstRow < 0 || firstColumn + columns > visualColumns || firstRow + rows > visualRows)
        {
            throw invalid("the grid does not fit its visual board.");
        }

        var tiles = new List<GameCatalogBattleBoardTile>(columns * rows);
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var tile = grid[column].Tile![row];
                var terrain = string.IsNullOrEmpty(tile.TileId)
                    ? throw invalid($"tile ({column}, {row}) has no TileId.")
                    : tile.TileId;
                tiles.Add(new GameCatalogBattleBoardTile(
                    column,
                    row,
                    terrain,
                    tile.Elevation ?? throw invalid($"tile ({column}, {row}) has no Elevation."),
                    terrain == BlockTile || tile.ForceUnplayable is not (null or 0)));
            }
        }

        var sets = (board.SpawnPointSets ?? throw invalid("'SpawnPointSets' is missing."))
            .Select(set => (IReadOnlyList<GameCatalogBattleBoardSpawn>)[
                .. (set.SpawnPointGroups ?? throw invalid("a spawn point set has no groups.")).SelectMany(group =>
                {
                    var team = group.TeamWithPlayerIndex ?? throw invalid("a spawn point group has no TeamWithPlayerIndex.");
                    return (group.SpawnPoints ?? throw invalid("a spawn point group has no points.")).Select(point =>
                    {
                        var spawn = new GameCatalogBattleBoardSpawn(
                            team,
                            point.Column ?? throw invalid("a spawn point has no Column."),
                            point.Row ?? throw invalid("a spawn point has no Row."),
                            point.SpawnPointType is WaveSpawnPoint or OnslaughtSpawnPoint,
                            point.SecondarySpawn is not (null or 0));
                        return spawn.Column < 0 || spawn.Column >= columns || spawn.Row < 0 || spawn.Row >= rows
                            ? throw invalid($"spawn point ({spawn.Column}, {spawn.Row}) is off the grid.")
                            : spawn;
                    });
                }),
            ])
            .ToArray();

        var platforms = (board.BossPlatforms ?? []).Select(platform =>
        {
            var hexes = (platform.Tiles ?? throw invalid("a boss platform has no tiles."))
                .Select(hex => new GameCatalogBattleBoardHex(
                    hex.Column ?? throw invalid("a boss platform tile has no Column."),
                    hex.Row ?? throw invalid("a boss platform tile has no Row.")))
                .ToArray();
            if (hexes.Length == 0 || hexes.Any(hex => hex.Column < 0 || hex.Column >= columns || hex.Row < 0 || hex.Row >= rows))
            {
                throw invalid("a boss platform has no tiles or a tile off the grid.");
            }

            return new GameCatalogBattleBoardBossPlatform(
                platform.Size ?? hexes.Length, hexes, platform.InitialSpawnPosition is not (null or 0));
        }).ToArray();

        GameCatalogBattleBoardHex OnGrid(DatamineBoardPosition? position, string what)
        {
            var hex = new GameCatalogBattleBoardHex(
                position?.Column ?? throw invalid($"a {what} has no Column."),
                position.Row ?? throw invalid($"a {what} has no Row."));
            return hex.Column < 0 || hex.Column >= columns || hex.Row < 0 || hex.Row >= rows
                ? throw invalid($"a {what} ({hex.Column}, {hex.Row}) is off the grid.")
                : hex;
        }

        var doors = (board.Doors ?? []).Select(door =>
        {
            var at = OnGrid(door.LogicalPosition, "door");
            var triggers = (door.DoorActivationTiles ?? [])
                .Select(tile => OnGrid(tile.LogicalPosition, "door trigger"))
                .ToArray();
            return new GameCatalogBattleBoardDoor(at.Column, at.Row, triggers);
        }).ToArray();

        return new GameCatalogBattleBoard(
            boardId, columns, rows, visualColumns, visualRows, firstColumn, firstRow, tiles, sets, platforms, doors);
    }

    // SpawnPointType values where the game spawns enemies during the battle: Onslaught (survival boards) and waves
    // (Legendary Events and a few campaign boards). 0 is a pre-placed hex, 12 a Space Hulk pre-placed hex.
    private const int OnslaughtSpawnPoint = 10;
    private const int WaveSpawnPoint = 11;

    private static InvalidOperationException InvalidBattleBoards(string message) =>
        new($"Dataset '{GameCatalogDatasets.BattleBoards}': {message}");
}
