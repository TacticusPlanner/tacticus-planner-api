## Why

Parasite of Mortrex battle 15 says 5 deploy slots, but its board (`Infested_SyncPvp_Arctic_05`, spawn set 1) has only 4 player hexes (Severyn, Dec 10 2026). It is the only quest battle of 85 where the datamine's `spawnpoints` and the board disagree; no more units can deploy than there are hexes.

## What Changes

- `deploySlots` is the smaller of the battle's `spawnpoints` and the player (team 0) hexes in its board's spawn set. A spawn set missing from the board, or one with no player hexes, fails the build.

## Capabilities

### Modified Capabilities

- `quest-events-dataset`: deploy slots capped at the board's player hexes.

## Impact

GameCatalog compiler (`EventDatamineReader.ReadDatamineQuestEvents` takes the board loader), quest-events served data (Parasite battle 15: 5 → 4).
