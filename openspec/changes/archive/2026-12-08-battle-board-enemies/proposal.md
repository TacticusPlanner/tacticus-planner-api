## Why

Battle maps show where you deploy and where enemies start, but not who starts there, and they draw every enemy spawn point the same. The game separates wave spawn points (Legendary Event, Onslaught and Space Hulk boards spawn their enemies there turn after turn) from pre-placed enemy hexes, and a battle's enemy list puts each enemy on its hex: enemy N of a battle's K-th enemy team starts on that team's N-th pre-placed spawn point (checked against in-game deploy screens of Fall of Cadia 9, Octarius Mirror Elite 1 and Octarius 45). Serving the spawn kind and each battle's enemies in game order lets the client put each enemy's portrait on its hex.

Companion change: `battle-board-enemies` in `tacticus-planner-apps` (wave spawners in yellow, enemy portraits on their hexes with details on tap, a second enemy faction in purple). This API half applies first.

## What Changes

- `battle-boards` spawns gain `wave` (boolean): true for a wave spawn point (the game's `SpawnPointType` is not 0, or `SecondarySpawn` is set).
- `battle-boards` records gain `bossPlatforms`: each guild raid boss platform's size, hexes and whether the boss can start on it (the boards' `BossPlatforms`, found by the Guild Raid datamine research thread).
- Campaign battles, quest event battles and Incursion battles gain `enemyLineup`: one array per enemy team in the battle's game order, each enemy `{ id, ladderIndex }` in game order (one entry per unit, no grouping), `ladderIndex` being the 1-based NPC ladder row the battle's grouped enemies already use.

## Capabilities

### Modified Capabilities

- `battle-boards-dataset`: spawns say whether they are wave spawn points; boards serve their guild raid boss platforms.
- `campaign-battles-dataset`: battles serve their enemy lineup.
- `quest-events-dataset`: battles serve their enemy lineup.
- `incursions-dataset`: battles serve their enemy lineup.

## Impact

- `TacticusPlanner.GameCatalog.Models`: `Wave` on `GameCatalogBattleBoardSpawn`, `BossPlatforms` on `GameCatalogBattleBoard`; `GameCatalogBattleEnemy` and `EnemyLineup` on the campaign, quest and Incursion battle records.
- `TacticusPlanner.GameCatalog.Compiler`: the board reader keeps the spawn type; the campaign, quest and Incursion readers keep their enemies' order.
- Manifest: the `battle-boards`, `campaign-battles`, `quest-events` and `incursions` hashes and the derived `schemaHash` move; the OpenAPI artifact gains the new fields.
- Additive for clients: no served field is renamed or removed.
