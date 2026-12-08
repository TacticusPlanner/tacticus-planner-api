# battle-boards-dataset Specification

## Purpose

Serve the grid, visual offsets and spawn point sets of every board a served battle plays on, so the client can draw any battle's board with its deployment hexes.

## Requirements

### Requirement: The battle-boards dataset serves every board a served battle uses

The catalog SHALL serve `battle-boards` at `/api/v1/game-catalog/battle-boards` in the standard dataset envelope and list it in the manifest. It SHALL hold one record per distinct `boardId` named by a served `campaign-battles` battle, `lre-battles` battle (`mapId`), `quest-events` battle, `incursions` tier battle, `raid-bosses` encounter or `guild-war` map, ordered by id (ordinal), read from the datamine `boards/{boardId}.json`.

#### Scenario: A board shared by several modes is served once

- **GIVEN** `LE1_21` is a Guild War map-pool board and a Legendary Event battle board
- **WHEN** the dataset is read
- **THEN** it has exactly one `LE1_21` record

#### Scenario: Boards no served battle uses are not served

- **GIVEN** the datamine has `Board_PVP_Test` and the Survival boards, which no served battle names
- **WHEN** the dataset is read
- **THEN** it has no record for them

### Requirement: A battle board record carries its grid and spawn sets

Each record SHALL carry exactly these fields, from the board file's `board` (the game's `BoardConfiguration`) and `visual` (`IdunBoardType`):

- `id` (string): the board id, equal to `board.Id`
- `columns` (integer), `rows` (integer): the logical grid, `board.Width` x `board.Height` pointy-top hexes, row 0 on the player's side
- `visualColumns` (integer), `visualRows` (integer): the visual board the art draws, `visual.Width` x `visual.Height`
- `visualFirstColumn` (integer), `visualFirstRow` (integer): where logical (0, 0) sits on the visual board, `visual.PlayableMinCol` and `visual.PlayableMinRow`
- `tiles` (array, row 0 first, each row by column ascending): each `{ column (integer), row (integer), terrain (string), elevation (integer), blocked (boolean) }` from `board.Tiles[column].Tile[row]`: `terrain` is `TileId`, `elevation` is `Elevation` (2 is ground), `blocked` is true when `TileId` is `Block` or `ForceUnplayable` is not 0
- `spawnPointSets` (array, game order, indexed by a battle's 0-based `spawnPointsSet`): each an array of `{ team (integer), column (integer), row (integer) }`, the set's groups flattened in game order, `team` being the group's `TeamWithPlayerIndex` (0 is the player's team; 1 and up are the other sides)

The server SHALL send ids and structured values only; board names, art and how a team is drawn are the client's.

#### Scenario: A board's grid and spawn sets

- **WHEN** a client reads the `PVP_desert_10` record
- **THEN** it is 7 x 10 on a 13 x 15 visual board starting at (3, 2), with 70 tiles whose first is `{ column 0, row 0, terrain Block, elevation 2, blocked true }`, and its set 1 lists team 0 spawns (0, 2), (1, 3), (3, 1), (5, 0), (6, 0) and 20 team 1 spawns, as the `guild-war` map serves them

### Requirement: Every served battle's board and spawn set resolve

The catalog build SHALL fail, naming the board and the dataset and battle that need it, when a served battle's board file is not on the datamine allowlist or the battle's `spawnPointsSet` is not an index of the board's `SpawnPointSets`.

#### Scenario: A bump adds a battle on a new board

- **GIVEN** a datamine bump adds a quest event battle on `C9_01` and `boards/C9_01.json` is not on the allowlist
- **WHEN** the catalog is built
- **THEN** the build fails naming `C9_01` and the quest event battle

#### Scenario: A spawn set out of range

- **GIVEN** an Incursion battle on a board with 3 spawn point sets names `SpawnPointsSet` 3
- **WHEN** the catalog is built
- **THEN** the build fails naming the board and the battle

### Requirement: A board file that does not hold together fails the build

The catalog build SHALL fail, naming the board, when its `board.Id` differs from the file's board id, `Width` or `Height` is not positive, `Tiles` is not `Width` columns of `Height` tiles, a tile has no `TileId` or `Elevation`, the logical grid does not fit the visual board, or a spawn point is off the logical grid.

#### Scenario: A board whose id does not match its file

- **GIVEN** `boards/C1_15.json` holds a board whose `Id` is `C1_16`
- **WHEN** the catalog is built
- **THEN** the build fails naming `C1_15`

### Requirement: The board allowlist names exactly the boards served battles use

The datamine allowlist SHALL list `boards/{boardId}.json` for every board a served battle uses and for no other board.

#### Scenario: A board no battle uses any more

- **GIVEN** a datamine bump drops the only battle on `C2_99` and the allowlist still lists `boards/C2_99.json`
- **WHEN** the catalog tests run
- **THEN** the allowlist test fails naming `C2_99`

### Requirement: Spawns say whether they are wave spawn points

Besides `team`, `column` and `row`, every spawn of a record's `spawnPointSets` SHALL carry `wave` (boolean): true for a wave spawn point, where the game spawns enemies during the battle instead of placing one at the start (the point's `SpawnPointType` is not 0 or its `SecondarySpawn` is not 0), false otherwise.

#### Scenario: A Legendary Event board's wave spawn points

- **WHEN** a client reads the `LE1_01` record
- **THEN** its set 0 lists 5 team 0 spawns with `wave` false and 2 team 1 spawns with `wave` true

#### Scenario: Pre-placed enemy hexes

- **WHEN** a client reads the `C2_01` record
- **THEN** every spawn of its set 1 has `wave` false

### Requirement: Boards serve their guild raid boss platforms

Every record SHALL carry `bossPlatforms` (array, game order, empty when the board has none) from the board's `BossPlatforms`: each `{ size, hexes, initial }`, where `size` is the boss's footprint in hexes, `hexes` the `{ column, row }` hexes it covers and `initial` true when the boss can start the battle there (`InitialSpawnPosition` is not 0).

#### Scenario: A Tervigon board

- **WHEN** a client reads the `GB_01` record
- **THEN** it has two initial 3-hex platforms, the first covering (2, 7), (2, 8) and (1, 8)

#### Scenario: A board without boss platforms

- **WHEN** a client reads the `C2_01` record
- **THEN** its `bossPlatforms` is empty

### Requirement: The build rejects broken boss platforms

The build SHALL fail, naming the board, when a boss platform has no tiles or a tile off the grid.

#### Scenario: A platform tile off the grid

- **WHEN** a board's boss platform lists a tile outside its grid
- **THEN** the build fails and names the board
