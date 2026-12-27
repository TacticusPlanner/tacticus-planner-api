# global-values-dataset Specification

## Purpose

Describes the served `global-values` dataset: the game-wide constants (energy, Onslaught and limited-battle stamina,
team size, trait variables, the energy shop ladder) built from the pinned datamine.

## Requirements

### Requirement: Global values are built from the pinned datamine files

The served `global-values` dataset SHALL be a one-element list built from the datamine copies `gameconfig/globalValues.json`
and `gameconfig/shop/staminaShopTiers.json`, with each shop tier resolved in `gameconfig/shop/products.json`.

#### Scenario: The shipped values

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** its record has `maxStamina` 60, `staminaRegenerationTime` 300, `wavesMaxStamina` 3,
  `wavesStaminaRegenerationTime` 57600, `minUnitsNeededForBattle` 3, `maxUnitsPossibleForBattle` 5 and 8 stamina shop
  tiers

### Requirement: The record carries the game's values under the game's names

The record SHALL carry `maxStamina`, `staminaRegenerationTime`, `staminaRegenerationAmount`, `wavesMaxStamina`,
`wavesStaminaRegenerationTime`, `wavesStaminaRegenerationAmount`, `campaignLevelMaxStamina`,
`campaignLevelStaminaRegenerationTime`, `campaignLevelStaminaRegenerationAmount`, `minUnitsNeededForBattle`,
`maxUnitsPossibleForBattle`, `terrifyingBonus`, `battleFatigueFleeChance`, `battleFatigueFleeChanceOverkill` and
`traitVariables` (the game's map, sorted by key), with times in seconds. It SHALL also carry
`eliteCampaignMinPowerLevel`, the Power Level that opens the Elite and Mirror Elite campaigns (the game's
`powerLevelNeededToUnlockEliteCampaign.PowerLevel`); a missing or non-positive value SHALL fail the load.

#### Scenario: A trait variable

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** `traitVariables.deathToTheFalseEmperorExtraHitChance` is 50

#### Scenario: Elite campaign Power Level

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** `eliteCampaignMinPowerLevel` is 25

### Requirement: Each energy shop tier is resolved to its rewards and cost

`staminaShopTiers` SHALL list the shop's products in game order, each as `productId`, `stamina`, `raidTickets`
(absent = 0) and `gems`.

#### Scenario: The first tier

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** the first tier is `product_stamina_00` giving 60 stamina and 10 raid tickets for 25 gems

### Requirement: Unmappable values fail startup

The catalog loader SHALL fail startup, naming `global-values` and the field or product, when a stamina or team value is
missing or not positive, the maximum team size is below the minimum, `terrifyingBonus` is missing, a battle-fatigue
chance is outside 0-100, `traitVariables` is missing or empty, the shop has no tiers, or a tier is not a
`products.json` product giving one `stamina:N` (and at most one `raidTicket:N`) for a gem cost.

#### Scenario: An unknown tier reward

- **GIVEN** a tier product whose rewards include `gems:5`
- **WHEN** the catalog loads
- **THEN** loading fails with an error naming `global-values` and the reward

### Requirement: The record carries the energy cap of each Power Level

The record SHALL carry `maxStaminaByPowerLevel`, the energy cap at each Power Level with level 1 first (the game's
`gameconfig/player.json` `powerLevelsConfig[].maxStamina`), while `maxStamina` stays the cap at level 1. An empty list, a
missing or non-positive cap, or a cap below the level before SHALL fail the load, naming the level.

#### Scenario: The energy cap at Power Level 62

- **WHEN** the dataset is served at datamine `v1.45.68.3243`
- **THEN** `maxStaminaByPowerLevel` has 100 entries, the first is 60, the 62nd is 147 and the last is 185

#### Scenario: A cap below the level before

- **WHEN** Power Level 2 has a lower cap than Power Level 1
- **THEN** the load fails and names Power Level 2

### Requirement: The record carries the Guild Raid damage tiers of each Power Level

The record SHALL carry `guildRaidDamageTiersByPowerLevel`: for each Power Level, level 1 first, the damage from which one
Guild Raid battle reaches each battle-end tier, lowest tier first (the game's `gameconfig/battles/guildBoss.json`
`battleEndTiers`, whose ranges of Power Levels are served level by level). Ranges that skip or repeat a Power Level, damage
that does not rise from 0, or a different number of tiers between levels SHALL fail the load, naming the Power Level.

#### Scenario: The damage tiers at Power Level 63

- **WHEN** the dataset is served at datamine `v1.45.68.3243`
- **THEN** the 63rd entry is `[0, 1, 52000, 173333, 346667, 520000]`

#### Scenario: A Power Level without damage tiers

- **WHEN** the ranges cover Power Levels 1 to 6 and then 8
- **THEN** the load fails and names Power Level 7
