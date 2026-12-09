## Purpose

Defines the backend game catalog's served `campaign-battles` dataset fields that describe the allies of each campaign group, so a client can filter and display campaign battles by ally traits using ids only, without parsing the raw datamine.

## Requirements

### Requirement: Campaign battles serve the allies of their campaign group

Every battle in the served `campaign-battles` dataset SHALL carry `alliesAlliance` (string, one `Alliance` value) and `alliesFactions` (string array of faction ids, non-empty). The values are read once per campaign group from the game and copied onto every battle of that group, so all battles of a group have identical allies. The server SHALL send ids only.

`alliesFactions` SHALL be the factions the group's campaigns allow (`unlockConditions.requiredUnits.allowedFactions`), in the catalog's faction order; `alliesAlliance` SHALL be the alliance of the group's faction. Storyline Standard/Elite groups of a campaign share their allies; mirror groups ally with the side the standard campaign opposes; each event group carries its own pair of allied factions.

#### Scenario: Storyline battle allies

- **WHEN** `campaign-battles` is served
- **THEN** every battle in `campaign3` and `elite3` has `alliesAlliance` `Xenos` and `alliesFactions` `["Orks"]`, and every battle in `mirror3` and `eliteMirror3` has `alliesAlliance` `Imperial` and all Imperial faction ids

#### Scenario: Event battle allies

- **WHEN** `campaign-battles` is served
- **THEN** every `Standard` and `Extremis` battle (challenge or not) in `eventCampaign4` has `alliesAlliance` `Imperial` and `alliesFactions` `["BlackTemplars", "Sisterhood"]`

### Requirement: Allies are validated at catalog load

Catalog load SHALL fail when a campaign group has no `alliesAlliance`, an unknown alliance value, an empty `alliesFactions`, or an `alliesFactions` id that is not a known faction.

#### Scenario: Unknown ally faction

- **GIVEN** a campaign group whose `alliesFactions` contains an id with no faction
- **WHEN** the catalog loads
- **THEN** validation throws naming the group and the unknown id

### Requirement: Campaign battles serve their lightning victory

Every battle of the served `campaign-battles` dataset SHALL carry `lightningVictoryTurns` (int or null): the battle's `lightningVictory` in `battles/campaigns.json`, null when the battle has none. Its `energyCost` remains the game's `staminaCost`.

#### Scenario: Indomitus lightning victories

- **WHEN** `campaign-battles` is served from datamine `v1.43.157.2989`
- **THEN** `campaign1` nodes 1 to 18 have `lightningVictoryTurns` null and node 19 has a number

### Requirement: Campaign definitions serve their campaign number

Every record of the served `campaign-definitions` dataset SHALL carry `number` (int): the trailing number of its first campaign's id (`campaign{n}`, `mirror{n}`, `elite{n}`, `eliteMirror{n}` or `eventStandard{n}`), so the four storyline groups of one campaign share a number and `eventCampaign{n}` has `n`. Catalog load SHALL fail when a storyline battle's `campaignId` differs from its group's number, or a storyline campaign id has no trailing number.

#### Scenario: Campaign numbers

- **WHEN** `campaign-definitions` is served
- **THEN** `campaign1` has `number` 1, `mirror2` 2, `elite4` and `eliteMirror4` 4, and `eventCampaign6` 6

### Requirement: Served campaign battles carry their Tacticus battle index

Every battle in the served campaign-battles dataset SHALL carry `battleIndex`: the zero-based index Tacticus's own campaign-progress payloads use to identify that battle, assigned independently within each `{campaignGroupId, type}` track in that track's canonical order. This lets a consumer resolve a synced battle-attempt record (`campaignId`, `type`, `battleIndex`) to a specific served battle for any campaign, including an event campaign whose challenge nodes share their preceding node's `nodeNumber` and so cannot be distinguished by `nodeNumber` alone.

#### Scenario: A standing campaign's battles index sequentially

- **GIVEN** a standing campaign group's battles, ordered by node number, with no challenge nodes
- **WHEN** the campaign-battles dataset is served
- **THEN** each battle's `battleIndex` equals its position in that order, starting at 0

#### Scenario: An event campaign's challenge node has its own battle index despite sharing a node number

- **GIVEN** an event campaign's Standard track where node 3's challenge battle is interleaved after node 3's regular battle, both carrying `nodeNumber` 3
- **WHEN** the campaign-battles dataset is served
- **THEN** the regular node-3 battle and its challenge battle carry two different, sequential `battleIndex` values within that track — not the same value and not derived from `nodeNumber`

#### Scenario: Each event tier indexes independently

- **GIVEN** an event campaign group with a Standard track and an Extremis track sharing one campaign group id
- **WHEN** the campaign-battles dataset is served
- **THEN** the Standard track's battles and the Extremis track's battles are each indexed starting at 0 within their own `type`, independently of the other track

### Requirement: Campaign battles serve their board and spawn point set

Each served campaign battle SHALL carry `boardId` (string), the raw battle's `BoardId` in `battles/campaigns.json`, and `spawnPointsSet` (integer), its `SpawnPointsSet`, 0 when absent. Together they name the record and spawn set to read in `battle-boards`.

#### Scenario: A storyline battle's board

- **GIVEN** Indomitus battle 24 is on `C1_23` with `SpawnPointsSet` 1
- **WHEN** the served battle `I24` is read
- **THEN** `boardId` is `C1_23` and `spawnPointsSet` is 1

### Requirement: Campaign battles serve their enemy lineup

Each served campaign battle SHALL carry `enemyLineup`: one array per enemy team, in the order of the battle's `units` lists, leaving out teams that fight with the player (`playerTeams` 1). Each team lists one `{ id (string), ladderIndex (integer) }` per unit in the game's order, repeats kept: `id` is the NPC id and `ladderIndex` the 1-based row of its served stat ladder that the battle's `detailedEnemyTypes` resolve the unit to.

#### Scenario: Two enemy teams

- **WHEN** a client reads Octarius battle 45 (`campaign3` battle `45`)
- **THEN** its `enemyLineup` has two teams: 10 Black Templars led by the Ancient, then a Termagant and two Ripper Swarms, which the game starts on the board's two enemy teams of spawn point set 0 in that order

#### Scenario: One unit per entry

- **WHEN** a client reads Fall of Cadia battle 9 (`campaign2` battle `09`)
- **THEN** its single team lists 3 Lascannon entries, then 9 Guardsman entries

### Requirement: Campaign battles serve their boss

Every battle of the served `campaign-battles` dataset SHALL carry `boss` (string or null): the battle's `boss` in `battles/campaigns.json`, the unit the game shows on a boss battle's map node, and null when the battle has none. On storyline battles it is a character id; on campaign-event battles it is an NPC id.

#### Scenario: Indomitus boss battles

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** `I15` has `boss` `necroWarden` and `I14` has `boss` null

#### Scenario: Campaign-event boss battles

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** the Death Guard event's Standard node 30 has `boss` `deathBossMortarion`

### Requirement: Campaign-event battles serve their rarity cap

Every battle of the served `campaign-battles` dataset SHALL carry `rarityCap` (string or null): for a campaign-event battle, its `rarity` in `liveEvents/campaignEvent.json`, the highest unit rarity the battle allows (`Common`, `Uncommon` or `Rare` on the Standard track, `Epic`, `Legendary` or `Mythic` on Extremis); null for every other battle. A rarity outside those six SHALL fail the compile.

#### Scenario: Blood Angels event sections

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** the Blood Angels event's Standard battles 01-11 have `rarityCap` `Common`, 12-22 `Uncommon` and 23-30 `Rare`, and its Extremis battles 01-11 `Epic`, 12-22 `Legendary` and 23-30 `Mythic`

#### Scenario: Storyline battles

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** every Indomitus battle has `rarityCap` null
