## ADDED Requirements

### Requirement: The settings carry the guild's tokens expectations

Guild Raid settings SHALL carry `tokens`. The settings read SHALL return it with the other settings, and the effective values SHALL be these defaults while none are stored:

| Field | Values | Default |
| --- | --- | --- |
| `tokens.mode` | `Fixed`, `PerDay` | `Fixed` |
| `tokens.perSeason` | 1 to 100 | `28` |
| `tokens.perDay` | 1 to 10 | `2` |
| `tokens.fullSpendAt` | 0 to the maximum below | `26` |
| `tokens.warnBelow` | 0 to `fullSpendAt` | `23` |
| `tokens.allowPersonalBands` | `true`, `false` | `true` |

`mode` decides a season's tokens: `perSeason` in `Fixed` mode, and in `PerDay` mode `perDay` × the season's token days (see `guild-raid-tokens`). Both numbers are stored in either mode, so switching modes keeps the other value. A player who spends `fullSpendAt` or more has spent in full, and a player under `warnBelow` falls short. `allowPersonalBands` lets each player colour the Tokens page with their own bands (see `user-settings`). The maximum for `fullSpendAt` is `perSeason` in `Fixed` mode, or `perDay` × the `guild-raid-season` definition's `intervalDays` (14) in `PerDay` mode.

`PUT guild/raid/settings` SHALL accept `tokens` alongside the other fields, and it SHALL be optional:

- When `tokens` is left out or null, the stored tokens settings (or the defaults) SHALL be kept, so a client that predates it keeps saving the rest. The save still moves the revision and records the change.
- When `tokens` is present, every field of it SHALL be required.
- It SHALL answer 400, storing nothing, when a field is missing or out of range, or when `warnBelow` > `fullSpendAt` or `fullSpendAt` > the maximum. The error SHALL name `warnBelow` when it is below 0 or above `fullSpendAt`, and `fullSpendAt` when that is above the maximum.

The revision, the 409 `concurrency` rule and who may save are those of the other settings.

Assumptions:

- A player's raid tokens regenerate at 2 a day through the whole 14-day cycle, the break day between seasons included.
- A season has 13 play days, so the most a player can spend in a season is 2 × 14 = 28.
- 28 is the guild default, not a game constant.

#### Scenario: New guild

- **GIVEN** a guild with no stored settings
- **WHEN** a linked member reads `GET guild/raid/settings`
- **THEN** `tokens` is `{ mode: Fixed, perSeason: 28, perDay: 2, fullSpendAt: 26, warnBelow: 23, allowPersonalBands: true }`

#### Scenario: Leader saves the tokens

- **GIVEN** a verified Leader who read revision 5
- **WHEN** they save revision 5 with `tokens` `{ mode: PerDay, perSeason: 28, perDay: 2, fullSpendAt: 24, warnBelow: 20, allowPersonalBands: false }`
- **THEN** the response is 200 with revision 6 and those values

#### Scenario: Older client saves without tokens

- **GIVEN** a guild whose stored `tokens.fullSpendAt` is 24
- **WHEN** a verified Leader saves the settings with no `tokens` field
- **THEN** the response is 200, the revision moves, and `tokens.fullSpendAt` is still 24

#### Scenario: Bands out of order

- **WHEN** a verified Leader saves `tokens` with `fullSpendAt` 20 and `warnBelow` 23
- **THEN** the response is 400 and nothing is stored

#### Scenario: Bands over the season's tokens

- **WHEN** a verified Leader saves `tokens` `{ mode: PerDay, perDay: 2, fullSpendAt: 29, … }`
- **THEN** the response is 400, since the maximum is 2 × 14 = 28
