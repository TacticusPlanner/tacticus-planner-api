## Why

`battle-boards` marked every Space Hulk spawn point as a wave spawn point (`SpawnPointType` 12, or `SecondarySpawn` set), so battle maps drew Space Hulk enemies as yellow wave spawners. Severyn pointed out (2026-12-08) that Space Hulk enemies are pre-placed like any campaign battle, and that the map opens sector by sector: stepping on certain hexes opens the next sector's door. Those trigger hexes should show in yellow instead.

## What Changes

- `wave` is true only for `SpawnPointType` 10 (Onslaught) and 11 (waves). Space Hulk points (type 12) are pre-placed.
- Spawns gain `secondary` (boolean): a spare point the game does not fill at the start (`SecondarySpawn` set, Space Hulk boards only). Battles field one enemy per primary point (checked on every Death Guard campaign battle).
- Records gain `doors`: each Space Hulk door's hex and the trigger hexes that open it (`Doors[].DoorActivationTiles`).

## Capabilities

### Modified Capabilities

- `battle-boards-dataset`: wave flag limited to wave spawn types, `secondary` spawns, Space Hulk `doors`.

## Impact

- `BattleBoardsDenormalizer`, `GameCatalogBattleBoard*` records, OpenAPI artifact, catalog snapshot. Companion apps PR draws trigger hexes in yellow and places Space Hulk enemies on their hexes.
