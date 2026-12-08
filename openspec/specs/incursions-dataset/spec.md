# incursions-dataset Specification

## Purpose

Describes the served `incursions` dataset: each Machine of War Incursion with its run tokens, enhancements, tiers,
battles and run map, built from the pinned datamine.

## Requirements

### Requirement: Incursions are built from the pinned datamine files

The served `incursions` dataset SHALL hold one record per MoW of the single event in the datamine copy
`gameconfig/liveEvents/mowEvent.json`, ordered by `availableFromUtc`, then `mowId`, with each run-map chest's type and
rewards from `gameconfig/loot/chests.json`.

#### Scenario: The shipped Incursions

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** it holds 11 MoWs, the first `astraOrdnanceBattery` and the last `necroReanimator`, each with 14 tiers from
  Common to Mythic

### Requirement: Each Incursion carries the event rules

Each record SHALL carry `availableFromUtc` (`yyyy-MM-ddTHH:mm:ssZ`), the game's `new` and `updated` flags,
`allowedFactions`, `tokens` (`start`, `max`, `regenSeconds`, `regenAmount`, `costPerRun`),
`minUnitsOfGrandAllianceNeeded`, `ohSoCloseOffer` and the `enhancements` its run maps use, keyed by enhancement id.

#### Scenario: The Broadside's event rules

- **WHEN** the dataset is served
- **THEN** the `tauBroadside` record has `availableFromUtc` `2024-12-02T08:00:00Z`, 10 allowed factions, tokens starting
  at 2 with a max of 3, 1 token regenerated every 72001 seconds and 1 spent per run, needs 3 Grand Alliance units, and
  its `enhancements` are exactly the ones its run-map nodes name, including `Heal_01`

### Requirement: Each tier carries its battles and run map

Each tier SHALL carry `index`, `rarity`, `battles` (`id`, `boardId`, `challenge`, `difficultyMultiplier`,
`lightningVictoryTurns`, `baseRewards`, `starRewards` for 1 to 3 stars, `enemies` grouped by `npcId` and `level` with
a `count`) and `nodes` (`index`, `depth`, `kind` of `battle`, `enhancement` or `chest`, `name`, the matching
`battleId`, `enhancementId` or `chest`, `unlockedBy` and `exclusiveWith` node indices). Rewards are the game's
`type[:amount]` strings.

#### Scenario: The Broadside's first battle

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** tier 0 battle `1` is on board `EC3_11` and pays `shards_tauBroadside:2`, `upgArmC005:2` and `upgDmgC015:3`

### Requirement: Unresolvable data fails the load

The load SHALL fail when a node names an unknown battle, enhancement or chest, a node type is unknown, a node's
`unlockedBy` or `exclusiveWith` is out of range, an enemy is not `npcId:level`, or a battle lacks three star rewards.
Validation SHALL report `InvalidIncursion` when the MoW, an allowed faction, a tier rarity or an enemy npc is not served.

#### Scenario: A run-map node names an unknown chest

- **WHEN** a node names chest `mowe_x_00_01` and `chests.json` has no such chest
- **THEN** the load fails with a message that the chest is missing

#### Scenario: Unserved references fail validation

- **WHEN** an Incursion names an unserved MoW, the faction `Squats`, the rarity `Shiny` or an unknown enemy npc
- **THEN** validation reports an `InvalidIncursion` error for each

### Requirement: Incursion battles serve their spawn point set

Each Incursion tier battle SHALL carry `spawnPointsSet` (integer): the raw battle's `SpawnPointsSet` in `liveEvents/mowEvent.json`, 0 when absent. With `boardId` it names the record and spawn set to read in `battle-boards`.

#### Scenario: A battle's spawn set

- **GIVEN** the first tier's first battle is on `C5_03` with `SpawnPointsSet` 9
- **WHEN** its served battle is read
- **THEN** `boardId` is `C5_03` and `spawnPointsSet` is 9

### Requirement: Incursion battles serve their enemy lineup

Each Incursion battle SHALL carry `enemyLineup`: a single team listing one `{ id (string), ladderIndex (integer) }` per raw `npcId:level` enemy in the raw order, repeats kept, with `ladderIndex` the 1-based level the grouped `enemies` serve.

#### Scenario: Order and repeats kept

- **GIVEN** an Incursion battle whose raw enemies are `A:3`, `B:3`, `A:3`
- **WHEN** a client reads it
- **THEN** its `enemyLineup` is `[[A 3, B 3, A 3]]` while `enemies` stays `[A 3 x2, B 3 x1]`
