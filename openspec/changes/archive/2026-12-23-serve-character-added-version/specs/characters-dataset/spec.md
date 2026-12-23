## ADDED Requirements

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
