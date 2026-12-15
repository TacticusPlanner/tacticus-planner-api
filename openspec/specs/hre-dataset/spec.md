# hre-dataset Specification

## Purpose

Describes the served `hre` dataset: each Hero Release Event with its hero, scoring, milestones, missions, leaderboard,
chest shop and Oh So Close offer, built from the pinned datamine.

## Requirements

### Requirement: Hero Release Events are built from the pinned datamine files

The served `hre` dataset SHALL hold one record per event of the datamine copy `gameconfig/liveEvents/heroReleaseEvent.json`,
ordered by id, with its missions from `gameconfig/quests/groups.json`, its leaderboard from `gameconfig/leaderboards.json`,
its chests from `gameconfig/loot/chests.json` and its chest shop from `gameconfig/shop/products.json`.

#### Scenario: The shipped events

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** it holds `hero_release_event_1` (orksWeirdboy, Rare to Legendary, Orks) and `hero_release_event_2`

### Requirement: Each event carries its milestones and missions

Each record SHALL carry `milestones` (each `scorePoints` and the `currency` it pays) and `missions` in chain order from
`questId` along `successorQuests`, each with `index` (from 1), `id`, `bonus` (true for the chain's last mission),
`currency`, `rewards` and `tasks` (`name`, `target`, `parameters`, `locaKey`). A task's `locaKey` SHALL be the
game's, or null when the game ships none; the client reads the task's in-game hint at
`MissionQuickLinks/TaskDetails_<locaKey>`, which tells variants of one task name apart.

#### Scenario: The Weirdboy event

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** its 36 milestones pay 6090 currency in total and its 21 missions pay 2000, the last being the bonus

#### Scenario: A task's hint key

- **WHEN** the dataset is served at datamine `v1.44.88.3089`
- **THEN** every task of both events carries a `locaKey`, and the Weirdboy event's mission 9 Psychic damage task carries
  `DealDamageOfProfileType_Psychic_description`

### Requirement: Each event carries its leaderboard and chest shop

Each record SHALL carry `leaderboard` (`id`, `dailyRewards` of `position` and `currency`, and `phases` of
`endOffsetDays` and `tiers` with `position`, `chestId`, `currency` and `shards`) and `chestShop` (`chestId`, `cost`,
`minShards`, `maxShards`, `rewards`, by chest id). `rewards` SHALL be every reward string of the chest. Event N SHALL
read `heroReleaseLeaderboard` for N = 1 and `heroReleaseLeaderboard_N` otherwise. Positions are the bracket's first
0-based position.

#### Scenario: First place

- **WHEN** the dataset is served at datamine `v1.43.157.2989`
- **THEN** position 0 pays 100 currency a day and its week-one chest holds 550 currency and 33 shards, and the first
  shop chest costs 100 currency for 10-11 shards

#### Scenario: A late crate

- **GIVEN** a chest paying `xpMythic:1` and `heroAscensionOrbMythic_Imperial:2` and no shards
- **THEN** its chest shop entry has 0-0 shards and both rewards in `rewards`

### Requirement: Unmappable events fail startup

The catalog loader SHALL fail startup, naming `hre` and the event, when an event name is not `hero_release_event_N`,
it lacks a hero, featured faction, `questId` or Oh So Close offer, a reward is not the expected `type:N` form, the
mission chain breaks, or a quest group, leaderboard or chest is missing.

#### Scenario: A missing leaderboard

- **GIVEN** an event `hero_release_event_2` and no `heroReleaseLeaderboard_2`
- **WHEN** the catalog loads
- **THEN** loading fails with an error naming `hre` and the leaderboard

### Requirement: Event references resolve

Validation SHALL fail startup with an `InvalidHre` error when an event's hero or a mission task's `heroId` is not a
served character, its rarities are unknown, its featured faction or a task's `factionId` is not a served faction, a
task's `factionTrait` is not an alliance, or a task's `damageProfileType` is not a served damage type.

#### Scenario: An unknown task faction

- **GIVEN** a mission task with `factionId` `Squats`
- **WHEN** the catalog is validated
- **THEN** an `InvalidHre` error names the mission and `Squats`

### Requirement: A 1.45 event serves chains instead of one mission chain

An event that lists `questGroups` instead of a `questId` (game update 1.45 on) SHALL serve `missions` empty and its
missions in `chains`. An event without `questGroups` SHALL serve `chains` empty.

#### Scenario: A 1.45 event

- **GIVEN** an event with `questGroups` and no `questId`
- **THEN** its `missions` is empty and its `chains` hold its missions

### Requirement: Chains are the event's own quests of each listed group

For each group of the event's `questGroups` that is not a Battle Pass group, in `questGroups` order, the record SHALL
take the group's quests named `hre<N>_` (N the event number) and split them into chains. A chain starts at a quest no
other quest lists as a successor and follows `successorQuests`. Chains of a group SHALL be ordered by the head quest's
`sortPriority` (highest first), then its name.

#### Scenario: Two events share a group

- **GIVEN** group `hre_free_chain` holds `hre1_free_chain_1_q1` → `hre1_free_chain_1_q2` and `hre2_free_chain_1_q1`
- **WHEN** event 1 lists `hre_free_chain`
- **THEN** event 1 serves one chain `free_chain_1` with two missions, and none of event 2's quests

#### Scenario: A broken chain

- **GIVEN** a quest whose successor is not in the group
- **WHEN** the catalog loads
- **THEN** loading fails with an error naming `hre`, the event and the quest

#### Scenario: A forked or unreachable quest

- **GIVEN** a quest with two successors, or quests that only name each other (a cycle with no head)
- **WHEN** the catalog loads
- **THEN** loading fails with an error naming the quest, rather than dropping its missions

### Requirement: Each chain carries its id, group and missions

Each chain SHALL carry `id` (the head quest's name without `hre<N>_` and a trailing `_q1`), `group`, `category` (the
group's category in `questGroups`), `premium` (true when the group name contains `premium`) and `missions` in the
mission shape, with `index` from 1 within the chain and `bonus` false.

#### Scenario: The premium chain

- **GIVEN** event 1 lists `hre_premium_week1` (category `weekly`) holding `hre1_premium_chain_week1_q1`
- **THEN** the chain's id is `premium_chain_week1`, its category `weekly` and `premium` is true

### Requirement: Each 1.45 event carries its Battle Pass currency and tracking number

Each record SHALL carry `trackingEventNumber` (the game's, null when absent) and `battlePass`: `dailyCurrency`, the
distinct `hreCurrency` amounts the event's daily Battle Pass group pays per quest, smallest first, and
`weeklyPremiumCurrency`, the largest `hreCurrency` amount a quest of its weekly premium Battle Pass group pays (0 when
none). Without Battle Pass groups, `dailyCurrency` SHALL be empty and `weeklyPremiumCurrency` 0.

#### Scenario: Daily difficulties

- **GIVEN** the event lists `battlepass_daily` whose quests pay `hreCurrency:6`, `hreCurrency:12` and `hreCurrency:18`
- **THEN** `battlePass.dailyCurrency` is `[6, 12, 18]`
