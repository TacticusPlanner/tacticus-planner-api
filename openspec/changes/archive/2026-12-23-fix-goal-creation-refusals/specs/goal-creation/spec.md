## ADDED Requirements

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
