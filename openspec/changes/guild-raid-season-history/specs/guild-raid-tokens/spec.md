## ADDED Requirements

### Requirement: Summarised seasons count from their summary

In the tokens read, a `Summary` season's cell SHALL count the player's battle hits and bomb hits from the season's summary rows, and SHALL equal what the season's hits gave before it was summarised. A season listed `NotLoaded` SHALL NOT be one of the tokens read's seasons until it is loaded.

#### Scenario: A summarised season keeps its cells

- **GIVEN** season 112, where player A had 27 battle hits and 4 bomb hits
- **WHEN** season 112 is summarised and the tokens read runs
- **THEN** A's cell for season 112 is `{ tokens: 27, bombs: 4 }`

#### Scenario: A loadable season is not a column

- **GIVEN** stored seasons 114 and 115, and loadable seasons 104 to 113
- **WHEN** the tokens read runs
- **THEN** `seasons` holds 114 and 115 only
