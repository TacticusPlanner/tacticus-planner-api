## ADDED Requirements

### Requirement: A goal can leave its levels to the player

A goal's config SHALL carry `manualXp`, false by default: the player levels the character without XP books, so the goal claims none and gets no XP date. It SHALL be accepted only on Character Rank and Character Ability goals. Creation sets it, and an edit replaces it only when the request sends it.

#### Scenario: Edit without the field

- **GIVEN** a Rank goal with `manualXp` true
- **WHEN** its notes are edited without sending `manualXp`
- **THEN** it stays true

#### Scenario: Goal that needs no levels

- **WHEN** an edit sets `manualXp` true on an Ascension goal
- **THEN** it is rejected with 400 for `details.manualXp` and nothing is saved
