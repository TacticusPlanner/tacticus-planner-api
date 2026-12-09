## Why

The quest page said Parasite of Mortrex battle 6 deploys 5 units, but its board shows 4 player hexes (Severyn, Dec 9 2026). `deploySlots` came from a fixed tier-position table that only matched some quests. The datamine battle carries its own count: `spawnpoints` equals the player hexes of the battle's spawn set in 84 of 85 battles.

## What Changes

- `deploySlots` is read from each raw battle's `spawnpoints` instead of the tier-position table; a battle without a positive `spawnpoints` fails the build.

## Capabilities

### Modified Capabilities

- `quest-events-dataset`: deploy slots come from the raw battle.

## Impact

`quest-events` dataset values change (Parasite, Weirdboy, Votan battle 5); the shape does not, so the OpenAPI contract is unchanged.
