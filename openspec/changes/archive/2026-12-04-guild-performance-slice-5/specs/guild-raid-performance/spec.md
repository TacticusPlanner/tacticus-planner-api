## ADDED Requirements

### Requirement: The newest stored season can be read as `latest`

The `{season}` segment of `GET guild/raid/seasons/{season}/hits` and `GET guild/raid/seasons/{season}/summary` SHALL accept a season number or `latest`, read case-insensitively. `latest` SHALL mean the highest season number the caller's guild stored, live or final. A guild with no stored season SHALL answer 404 `guildRaidSeasonNotFound` for `latest`, as for an unknown number. Any other value SHALL answer 400. Both responses SHALL carry `season`, the number they answered for.

#### Scenario: First visit

- **GIVEN** a guild that stored seasons 113 (final) and 114 (live)
- **WHEN** a verified Member reads `GET guild/raid/seasons/latest/summary`
- **THEN** the response is season 114's summary with `season` 114, and `seasons` lists 114 and 113

#### Scenario: Nothing stored yet

- **GIVEN** a registered guild with no stored season
- **WHEN** a caller reads `latest`
- **THEN** the response is 404 `guildRaidSeasonNotFound`

#### Scenario: Malformed season

- **WHEN** a caller reads `GET guild/raid/seasons/newest/summary`
- **THEN** the response is 400

### Requirement: Encounters carry their place in the fight order

Each `enemies` entry SHALL carry `bossId` (the boss of its set, as the filter resolves it; the entry's own `unitSetId` for a main boss), `set` and `encounterIndex` (0 boss, 1 left prime, 2 right prime). Each `availableBosses` pair SHALL carry `set`. Where the same unit set and difficulty appear in more than one set, the lowest set SHALL be used. Fight order SHALL be difficulty, then set, then encounter index, and `enemies` SHALL be sorted in it. The web needs no catalog lookup to order or group encounters.

#### Scenario: A prime under its boss

- **GIVEN** Legendary set 2 is `guildBossAvatarMagnus` with hits on it and on its left prime
- **WHEN** a caller reads the summary with `encounters=All`
- **THEN** the prime's entry has `bossId` `guildBossAvatarMagnus`, `set` 2 and `encounterIndex` 1, and follows the boss's entry

### Requirement: The summary carries the filter's overall figures

The summary SHALL carry `overall`: the same shape as an `enemies` entry without its identity fields, computed over every hit in the filter. That is `hits`, `players`, `averageDamage`, `maxDamage` and up to five `topHits`, under the same rules per level as `enemies`: average only at `Own`, null at `None`. `averageDamage` SHALL be the mean damage of every hit in the filter, not a mean of the per-enemy averages.

#### Scenario: All encounters

- **GIVEN** a filter matching 3 hits of 100, 200 and 600 by two players on two enemies
- **WHEN** a `WholeGuild` caller reads the summary
- **THEN** `overall` has `hits` 3, `players` 2, `averageDamage` 300 and `maxDamage` 600

### Requirement: Loops carry outcomes, bombs, members, HP and times

Each `loops` row (one loop, one boss: its difficulty and set) SHALL carry, besides `loop`, `unitSetId`, `difficulty`, `set`, `bossHits`, `leftPrimeHits` and `rightPrimeHits`:

| Field | Type | Derivation from the loop's hits on the boss (encounter index 0) and its primes (1 and 2) |
|---|---|---|
| `bossOutcome`, `leftPrimeOutcome`, `rightPrimeOutcome` | `Killed` \| `Alive` \| `Skipped` \| `NotStarted` | per encounter, below |
| `bombs` | int | bomb hits on the three encounters |
| `members` | int | distinct players with any hit, battle or bomb, on the three encounters |
| `bossRemainingHp` | int, nullable | the lowest remaining HP reported by a hit on the boss; null without one |
| `bossMaximumHp` | int, nullable | the highest maximum HP reported by a hit on the boss; null without one |
| `firstHitAt`, `lastHitAt` | timestamp | completion time of the earliest and latest hit, battle or bomb, on the three encounters |

An encounter's outcome SHALL be `Killed` when a hit on it, battle or bomb, left it at 0 HP; else `Alive` when it has hits; else, for a prime, `Skipped` when the boss has a hit in the loop; else `NotStarted`. Rows keep V1's loop rule and remain season-wide, ignoring the filter, with the same visibility per level as `loops` today (null at `Own`).

Assumptions: a prime is optional, so a boss can be hit while a prime has none; bombs spend no raid token, so they count in `bombs` and `members` but never in the `*Hits` token counts.

#### Scenario: Worked example

- **GIVEN** loop 1 at Legendary set 2, `guildBossAvatarMagnus`, with: player A two battle hits on the left prime (index 1), the second leaving it at 0 HP; player B one bomb on the boss leaving 30,100,000 of 37,500,000 HP; player C one battle hit on the boss leaving 21,400,000 HP; no hit on the right prime; first hit at 10:00, last at 14:05
- **WHEN** a `OwnAndAggregates` caller reads the summary
- **THEN** that row has `bossHits` 1, `leftPrimeHits` 2, `rightPrimeHits` 0, `leftPrimeOutcome` `Killed`, `bossOutcome` `Alive`, `rightPrimeOutcome` `Skipped`, `bombs` 1, `members` 3, `bossRemainingHp` 21,400,000, `bossMaximumHp` 37,500,000, `firstHitAt` 10:00 and `lastHitAt` 14:05

#### Scenario: Primes before the boss

- **GIVEN** a loop row where only the right prime has hits, none of them a kill
- **WHEN** the summary is read
- **THEN** `rightPrimeOutcome` is `Alive`, and `bossOutcome` and `leftPrimeOutcome` are `NotStarted`
