## MODIFIED Requirements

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

## ADDED Requirements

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
