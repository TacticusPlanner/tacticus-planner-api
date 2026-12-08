## Context

The `guild-war` dataset already embeds each map's board grid (`guild-war-board-grids`): `GuildWarDenormalizer` reads `boards/<boardId>.json` for the 17 map-pool boards and serves the grid with the season's attacker and defender spawns. The other modes serve only a `boardId` (campaign battles not even that), and the apps show curated images for some of them.

Companion apps change: `battle-boards-for-all-modes`.

## Goals / Non-Goals

**Goals:** one dataset with the grid of every board a served battle uses; each served battle names its board and spawn set; a bump that adds a board fails the build until its grid is pulled.

**Non-goals:** enemy placement per spawn point, boss platforms, doors and rooms, MoW spawn positions, Survival/Onslaught/Arena/PvP boards (no served battles use them). The `guild-war` embedded `board` stays as is (removing it waits until the apps read `battle-boards`).

## Decisions

### One `battle-boards` dataset keyed by board, every spawn set served

Boards repeat across modes (an LE board is reused in quests and Incursions), and a battle only needs `(boardId, spawnPointsSet)` to find its spawns. So the grid is served once per board, with all of the board's spawn point sets in game order, and battles reference it. Serving only the sets battles use would need renumbering or holes; every set costs about 1 MB raw, which is acceptable.

A spawn serves its `team` (`TeamWithPlayerIndex`) instead of the Guild War split into attacker/defender: campaign and Incursion boards have up to seven teams (team 0 is always the player; 1 and up are enemy groups or neutral). The client draws team 0 as the player's deployment and every other team as the enemy's.

Alternative considered: embed the grid in each battle like `guild-war`. Rejected: about 1,900 served battles over 640 boards would repeat each grid three times on average and bloat four datasets.

### Which boards are served

The union of the `boardId`s of the finished served views: `campaign-battles`, `lre-battles`, `quest-events`, `incursions` (tier battles), `raid-bosses` (encounters) and `guild-war` (maps), ordered by id. The dataset is built after those views. Building from the views (not from every raw battle config) keeps the dataset to what a client can reach.

### Allowlist and failure

`files.txt` lists each board file (no globs, as today). Loading a board that is not embedded fails the build, naming the board and the battle that needs it. `BattleBoardsAllowlistTests` fails when the allowlist lists a board no served battle uses, so the list stays exact. A datamine bump that adds a board therefore fails until the board line is added and pulled; the `tp-bump-datamine` skill gains that step.

### Derivations

- `columns`/`rows` = `board.Width`/`Height`; `visualColumns`/`visualRows` = `visual.Width`/`Height`; `visualFirstColumn`/`visualFirstRow` = `visual.PlayableMinCol`/`PlayableMinRow`.
- `tiles` = `board.Tiles[column].Tile[row]`, row 0 first, then by column; `blocked` = `TileId` is `Block` or `ForceUnplayable` ≠ 0.
- `spawnPointSets[i]` = `board.SpawnPointSets[i]`'s groups flattened in game order to `{ team, column, row }`.
- A battle's `spawnPointsSet` = the raw `SpawnPointsSet` (`spawnPointsSet` in guild raid configs), 0 when absent, unchanged.

Shared reading with `GuildWarDenormalizer` (tile, size, fit checks) moves to one helper so both read boards the same way.

## Risks / Trade-offs

- [Dataset size, ~3.7 MB raw / ~170 KB gzipped, synced on first load and on every bump that changes a board] → acceptable next to `npc-encounters`/`lre-battles`; tiles are the bulk and are needed for terrain and blocked hexes.
- [Compiler source grows by ~25 MB of board JSON] → embedded in the compiler only; the compiled runtime carries the served dataset.
- [A bump adds boards] → the build fails with the board and battle named; adding the allowlist line fixes it.

## Migration

No EF Core migration. Additive contract: the deployed apps ignore the new dataset and fields.
