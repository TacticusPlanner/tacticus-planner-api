# goal-creation Specification

## Purpose
Defines what a goal creation request may set on each new goal beyond its target, kind and dependencies.

## Requirements

### Requirement: Creation may set each goal's notes

Each goal in a `POST /goals` request MAY carry `notes` (string or null). Notes SHALL follow the same rule as the edit route's `details.notes`: at most 2000 characters, stored as sent, null meaning no notes. A goal's notes SHALL be saved on that goal only and returned in its detail. Notes over the limit SHALL be a 400 validation problem naming that goal's `notes`, and nothing is created.

#### Scenario: Notes on one goal of two

- **WHEN** a request creates a Rank and an Ascension goal with notes "For Guild Raid" on the Rank goal only
- **THEN** the Rank goal's detail has that note and the Ascension goal's notes are null

#### Scenario: Notes too long

- **WHEN** a goal in the request carries 2001 characters of notes
- **THEN** the response is 400 `validation` naming that goal's notes, and no goal is created

### Requirement: A profile holds at most 200 non-archived goals per goal type

A profile SHALL hold at most 200 goals of one goal type outside Archived. Active, Paused and Completed goals count; Archived goals do not. A `POST /goals` that would put a type over the cap SHALL be a 400 with `issueCode` `goalLimitReached` on `goals`, and SHALL create no goal. The count SHALL be read under the profile lock. The cap also bounds the unpaginated non-archived `GET /goals` list.

#### Scenario: Batch crosses the cap

- **GIVEN** a profile with 199 non-archived Rank goals
- **WHEN** it posts two new Rank goals in one request
- **THEN** the response is 400 `goalLimitReached` and neither goal is created

#### Scenario: Archived goals do not count

- **GIVEN** a profile with 200 Rank goals, 10 of them Archived
- **WHEN** it posts one new Rank goal
- **THEN** the goal is created

### Requirement: Snapshot resource lists are bounded

On each goal in a `POST /goals` request, `snapshot.initialRequirement` and `snapshot.initialInventoryContribution` SHALL each hold at most 250 entries. Their resource ids SHALL be distinct after trimming, at most 128 characters long, and each a Game Catalog upgrade material id. A violation SHALL be a 400 that creates nothing.

#### Scenario: Snapshot resource that is not an upgrade material

- **WHEN** a goal's `initialRequirement` names a resource id absent from the catalog's upgrades
- **THEN** the response is 400 and no goal is created

#### Scenario: Repeated snapshot resource id

- **WHEN** a goal's `initialRequirement` lists the same resource id twice
- **THEN** the response is 400 `validation` and no goal is created

### Requirement: Upgrade targets and dependency indexes are bounded

On each goal in a `POST /goals` request:

- `config.upgrade` SHALL be present only on an Upgrade goal, and SHALL hold at most 250 targets;
- `dependsOnIndex` entries SHALL be distinct.

A violation SHALL be a 400 that creates nothing.

#### Scenario: Upgrade target on a Rank goal

- **WHEN** a Rank goal carries `config.upgrade`
- **THEN** the response is 400 and no goal is created

#### Scenario: Repeated dependency index

- **WHEN** a goal's `dependsOnIndex` is `[0, 0]`
- **THEN** the response is 400 `validation` and no goal is created

### Requirement: A start older than the synced roster is raised to it

On each goal in a `POST /goals` request, a Rank, Ascension or Ability start below the unit's current synced level SHALL be raised to that level before the goal is validated and stored, since a client fills its starts from a roster it cached earlier. A raised Rank start SHALL carry no applied slots. An ability track whose end is below its raised start SHALL end at that start (not advanced). The snapshot of a goal whose start was raised SHALL hold the unit's synced levels and empty resource lists. The request SHALL be a 400 only when its target is not above the raised start, or when raising leaves two of its goals with the same target key.

#### Scenario: Rank start below the current rank

- **GIVEN** a character synced at Gold1
- **WHEN** a Rank goal is created from Silver3 to Gold3
- **THEN** the goal is created, starting at Gold1 and ending at Gold3

#### Scenario: Unadvanced ability track moved on

- **GIVEN** a character synced at active 30, passive 25
- **WHEN** an Ability goal is created with active 29 to 35 and passive 24 to 24
- **THEN** the goal is created with active 30 to 35 and passive 25 to 25

#### Scenario: Target already reached

- **GIVEN** a character synced at Gold1
- **WHEN** a Rank goal is created from Silver3 to Gold1
- **THEN** the response is 400 and no goal is created

#### Scenario: Ability milestones the unit has passed on one track

- **GIVEN** a character synced at active 30, passive 25
- **WHEN** one request creates Ability goals of active 27 to 28 and active 27 to 30, both with passive 24 to 28
- **THEN** the response is 400, not a slot conflict, and no goal is created

#### Scenario: Snapshot from the older roster

- **GIVEN** a Machine of War synced at primary 32
- **WHEN** an Ability goal is created with primary 29 to 35 and a snapshot holding level 29 and the materials from 29
- **THEN** the stored snapshot holds level 32 and no materials
