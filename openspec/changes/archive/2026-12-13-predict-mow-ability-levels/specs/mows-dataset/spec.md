## ADDED Requirements

### Requirement: MoW recipes are extended to level 65

Each served MoW ability's `recipes` (one row per level from 2) SHALL be extended to 64 rows by repeating its last game row. Rows the game ships SHALL be served unchanged. The client reads which levels are predicted from the `mow-upgrade-costs` rungs.

#### Scenario: The shipped recipes

- **WHEN** the dataset is served at datamine `v1.44.648.3152`
- **THEN** every ability has 64 recipe rows, and rows 61 to 64 (levels 62 to 65) repeat row 60 (level 61)
