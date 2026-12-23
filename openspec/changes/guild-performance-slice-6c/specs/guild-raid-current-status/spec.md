## ADDED Requirements

### Requirement: The active season names the boss defeated last

The active-season object SHALL carry `lastDefeated`: null while the season has no main-boss kill, else `{ unitSetId, difficulty, setIndex, defeatedAt }` of the latest main-boss hit that left the boss at 0 HP. `defeatedAt` is that hit's completion time. Both the read and the refresh SHALL return it. It SHALL NOT name the player who made the hit.

#### Scenario: After a kill

- **GIVEN** a season whose latest main-boss hit defeated Ghazghkull at 14:02
- **WHEN** a linked member reads the raid status
- **THEN** `boss.isUpcoming` is true, and `lastDefeated` names Ghazghkull's unit set with `defeatedAt` 14:02

#### Scenario: No kill yet

- **GIVEN** a season with no defeated main boss
- **WHEN** a linked member reads the raid status
- **THEN** `lastDefeated` is null
