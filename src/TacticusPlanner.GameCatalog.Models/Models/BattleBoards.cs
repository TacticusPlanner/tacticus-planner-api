namespace TacticusPlanner.GameCatalog.Models;

// ---- served view (battle-boards) ---------------------------------------------------------------------
//
// One record per board a served battle uses (campaign-battles, lre-battles, quest-events, incursions, raid-bosses,
// guild-war), read from the datamine boards/<boardId>.json. A battle names its record by boardId (lre-battles: mapId)
// and its spawn set by spawnPointsSet, a 0-based index into SpawnPointSets.

// A board: columns x rows pointy-top hexes, row 0 on the player's side, placed on the game's larger visual board
// (visualColumns x visualRows, the art's grid) with logical (0, 0) at (visualFirstColumn, visualFirstRow). Tiles are
// row 0 first, each row left to right. Each spawn point set lists its spawns in game order.
public sealed record GameCatalogBattleBoard(
    string Id,
    int Columns,
    int Rows,
    int VisualColumns,
    int VisualRows,
    int VisualFirstColumn,
    int VisualFirstRow,
    IReadOnlyList<GameCatalogBattleBoardTile> Tiles,
    IReadOnlyList<IReadOnlyList<GameCatalogBattleBoardSpawn>> SpawnPointSets,
    IReadOnlyList<GameCatalogBattleBoardBossPlatform>? BossPlatforms = null,
    IReadOnlyList<GameCatalogBattleBoardDoor>? Doors = null
);

// A Space Hulk door (game order): the hex it stands on, closing off the next sector, and the trigger hexes that open it
// when a unit steps on one.
public sealed record GameCatalogBattleBoardDoor(int Column, int Row, IReadOnlyList<GameCatalogBattleBoardHex> Triggers);

// A guild raid boss's platform (game order): the size hexes it covers, and whether the boss can start the battle on it
// (initial). A board with several initial platforms lets the boss start on any one of them.
public sealed record GameCatalogBattleBoardBossPlatform(int Size, IReadOnlyList<GameCatalogBattleBoardHex> Hexes, bool Initial);

public sealed record GameCatalogBattleBoardHex(int Column, int Row);

// A hex: terrain is the game's tile id (Grass, Water, Bridge, DryBush, Swamp, Block…), elevation the game's level (2 is
// ground), blocked whether units can't stand on it (a Block tile or one the game forces unplayable).
public sealed record GameCatalogBattleBoardTile(int Column, int Row, string Terrain, int Elevation, bool Blocked);

// A spawn point: team is the game's TeamWithPlayerIndex (0 is the player's team; 1 and up are the other sides); wave
// marks a wave spawn point, where the game spawns enemies during the battle (SpawnPointType 10 Onslaught or 11 wave)
// rather than placing one there at the start. Space Hulk points (SpawnPointType 12) are pre-placed. Secondary marks a
// spare point the game does not fill at the start (SecondarySpawn set, Space Hulk boards).
public sealed record GameCatalogBattleBoardSpawn(int Team, int Column, int Row, bool Wave = false, bool Secondary = false);

// One unit of a battle's enemy lineup: the NPC and the 1-based row of its served stat ladder.
public sealed record GameCatalogBattleEnemy(string Id, int LadderIndex);

