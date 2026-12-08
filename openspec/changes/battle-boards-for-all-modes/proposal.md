## Why

Only Guild War maps show the game's board with its hex grid and deployment hexes. Legendary Event and quest battles show hand-made crops with the spawns painted in, Incursions show the plain art, guild raids and campaigns show no board, and many boards have no picture at all (45 of 83 quest boards, 7 LE boards, 8 Incursion boards). The game ships every board's grid and spawn sets (data-mines `raw/boards/`) and its art (`sprites/boards/`), so every mode can be drawn the way Guild War is, with no gaps.

Companion change: `battle-boards-for-all-modes` in `tacticus-planner-apps` (ships the art for every served board and draws each mode's board with the shared battle board). This API half applies first.

## What Changes

- A new served dataset `battle-boards`: one record per board any served battle uses (campaign battles, Legendary Event battles, quest events, Incursions, guild raid encounters, Guild War maps), with its logical grid, where it sits on the visual board, every tile's terrain, elevation and blocked flag, and every spawn point set with each spawn's team.
- Legendary Event battles, Incursion battles and raid-boss encounters serve `spawnPointsSet`; campaign battles serve `boardId` and `spawnPointsSet`. Quest events and Guild War maps already do.
- Every board a served battle uses joins the datamine allowlist. The build fails when a served battle names a board that is not on it, so a datamine bump that adds a board cannot ship without its grid.

## Capabilities

### New Capabilities

- `battle-boards-dataset`: the `battle-boards` dataset.

### Modified Capabilities

- `legendary-event-battles-dataset`: battles carry their spawn point set.
- `incursions-dataset`: battles carry their spawn point set.
- `raid-bosses-dataset`: encounters carry their spawn point set.
- `campaign-battles-dataset`: battles carry their board and spawn point set.

## Impact

- `TacticusPlanner.GameCatalog.Compiler`: about 640 `boards/<boardId>.json` files join `Data/datamine/files.txt` (embedded in the compiler only; never shipped). New `BattleBoardsDenormalizer`, validation that every served battle's board and spawn set resolve, and a test that the allowlist names exactly the boards served battles use.
- `TacticusPlanner.GameCatalog.Models`: `GameCatalogBattleBoard` and friends; `SpawnPointsSet` on the LE, Incursion, raid and campaign battle records and `BoardId` on campaign battles.
- Manifest: a new `battle-boards` hash; the `lre-battles`, `incursions`, `raid-bosses`, `campaign-battles` hashes and the derived `schemaHash` move. The OpenAPI artifact gains the board types and the new fields.
- The dataset is about 3.7 MB of JSON (about 170 KB gzipped).
- Additive for clients: no served field is renamed or removed. The `guild-war` dataset keeps its embedded `board` for the deployed client.
