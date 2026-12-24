## ADDED Requirements

### Requirement: V1's manually farmed XP is carried onto Rank goals

A V1 Rank goal with `manuallyFarmXp` on SHALL import as a Rank goal with `manualXp` true. Any other imported goal SHALL have it false.

#### Scenario: Manually farmed Rank goal

- **GIVEN** V1 has a Rank goal with "Manually farm XP" on
- **WHEN** goals are imported
- **THEN** the created Rank goal has `manualXp` true
