# characters-dataset Specification

## Purpose
Describes where the served `characters` dataset's unit records come from: the pinned datamine's lineup and ability tables, with the field mapping and load checks that keep the served shape.

## Requirements

### Requirement: Characters are read from the pinned datamine

Every `gameconfig/units/lineup.json` unit without the `MachineOfWar` trait SHALL be served as a character, grouped under `units-<faction>` (lowercased `FactionId`) and ordered by id. The catalog SHALL keep no hand-kept unit files.

#### Scenario: The shipped characters

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** it serves 119 characters

### Requirement: Character stats and weapons map from the lineup entry

`name`, `initialRarity`, `movement` SHALL come from `name`, `BaseRarity`, `Movement`. `health`, `damage`, `armour` SHALL come from `stats.Health`, `stats.Damage`, `stats.FixedArmor`. Melee and ranged SHALL come from `weapons[0]` and `weapons[1]` (`DamageProfile`, `hits`, `Range`). `traits` SHALL be the game's without `Hero`, and `equipmentSlots` SHALL be `itemSlots`.

#### Scenario: Hero trait dropped

- **GIVEN** a character with traits `["Hero", "Psyker"]`
- **WHEN** it is read
- **THEN** its `traits` are `["Psyker"]`

### Requirement: Character abilities and rank-ups map from the lineup entry

Ability ids SHALL keep game order. Each damage list SHALL be the distinct `damageProfile` / `damageProfile_N` constants of those abilities in `abilities.json`, sorted ordinally. `rankUpUpgrades` SHALL have one row per `upgrades` entry, ranked `Stone1`, `Stone2`, … in order.

#### Scenario: Damage profiles are sorted

- **GIVEN** a character whose active ability has `damageProfile` `Power` and `damageProfile_2` `Bolter`
- **WHEN** it is read
- **THEN** its `activeAbilityDamage` is `["Bolter", "Power"]`

#### Scenario: Rank-up rows

- **GIVEN** a character with two `upgrades` rows
- **WHEN** it is read
- **THEN** its `rankUpUpgrades` are `Stone1` and `Stone2`, each with that row's six ids

### Requirement: An unreadable character fails startup

Loading SHALL fail, naming the unit, when its first weapon has a range, it has more than two weapons, it names an ability `abilities.json` does not define, or it has more rank-up rows than there are ranks.

#### Scenario: A ranged-only weapon list

- **GIVEN** a character whose only weapon has a `Range`
- **WHEN** the catalog loads
- **THEN** loading fails naming the character

### Requirement: Rank-up rows with placeholder upgrades are served as a prediction

A placeholder is a non-craftable `upgrades.json` entry named `Coming soon`. A served `rankUpUpgrades` row (`{ rank, upgradeIds[6], predicted? }`) that holds one SHALL take, in each placeholder slot, the previous row's upgrade at that slot and SHALL carry `predicted: true`. Rows without a placeholder SHALL be served as shipped, without `predicted`. Raw characters SHALL keep the game's ids. The client derives the display from `rank` and `predicted`.

#### Scenario: The shipped Adamantine II to III row

- **WHEN** the dataset is served at datamine `v1.44.648.3152`
- **THEN** every character's `Adamantine2` row has the same `upgradeIds` as its `Adamantine1` row and `predicted: true`, no served row holds a placeholder id, and no other row has `predicted`

#### Scenario: A partly revealed row

- **GIVEN** a character whose `Adamantine1` row is `[a, b, c, d, e, f]` and whose `Adamantine2` row is `[x, upgHpCS, y, upgDmgCS, z, upgArmCS]`
- **WHEN** it is served
- **THEN** its `Adamantine2` row is `[x, b, y, d, z, f]` with `predicted: true`

#### Scenario: The game reveals the row

- **WHEN** a datamine's `Adamantine2` row holds no placeholder
- **THEN** the row is served as the game ships it, without `predicted`

### Requirement: An unpredictable placeholder fails the build

Loading SHALL fail, naming the character and rank, when the first row holds a placeholder or a placeholder slot's previous-row upgrade is a placeholder too.

#### Scenario: Two unrevealed ranks

- **GIVEN** a character whose `Adamantine1` and `Adamantine2` rows hold a placeholder in the same slot
- **WHEN** the catalog compiles
- **THEN** the build fails naming the character and the `Adamantine1` row

### Requirement: A character says which game version added it

A served character SHALL carry `addedInVersion`, the game version as `major.minor` whose files first held it, and SHALL omit the field for a character already present in 1.43. The version SHALL come from `Data/curated/character-added-versions.json`, an object from character id to `major.minor` or `null`.

#### Scenario: A character added in the current version

- **WHEN** the dataset is served at datamine `v1.45.68.3243`
- **THEN** `astarLibrarian` (Reszan) and `templGrimaldus` (Grimaldus) have `addedInVersion: "1.45"`, and `astarTerminator` (Obael) has `"1.44"`

#### Scenario: An older character

- **WHEN** the dataset is served
- **THEN** `ultraCalgar` has no `addedInVersion`

### Requirement: Every character's added version is curated

Loading SHALL fail, naming `character-added-versions` and the character, when a served character has no entry, an entry is not a served character, or a version is neither `major.minor` nor `null`.

#### Scenario: A new character in a datamine bump

- **GIVEN** a datamine whose lineup has a character that `character-added-versions.json` does not list
- **WHEN** the catalog loads
- **THEN** loading fails naming the character
