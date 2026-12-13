## ADDED Requirements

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
