## Purpose

Decides how much of each Guild Raid season a guild keeps. The two newest seasons are kept in full; older seasons are kept as per-player, per-enemy summaries, and past seasons the guild never stored can be loaded from Tacticus as summaries. Tokens, Performance and per-boss averages keep their history at a fraction of the storage.

## ADDED Requirements

### Requirement: Two seasons are kept in full

A guild's two newest stored seasons, by season number, SHALL keep their hits (detail `Full`). A season loaded as a summary SHALL NOT count as one of the two, and SHALL NOT become `Full`.

Every older final season with detail `Full` SHALL be summarised: its summary rows SHALL be stored, its hits and their units deleted, and its detail set to `Summary`, all in one transaction. A season SHALL NOT be summarised while it is not final. Summarising SHALL run in a successful `POST guild/raid-status/refresh`, at most one season per refresh, oldest first. Summary rows SHALL be kept until the guild's registration is deleted.

#### Scenario: A new season starts

- **GIVEN** a guild with full seasons 113 and 114, and 114 just became final
- **WHEN** a refresh stores live season 115
- **THEN** that refresh summarises season 113, and seasons 114 and 115 keep their hits

#### Scenario: Between seasons

- **GIVEN** a guild with full final seasons 113 and 114, and no active season
- **WHEN** refreshes succeed
- **THEN** both keep their hits

#### Scenario: Existing history after deploy

- **GIVEN** a guild with full seasons 108 to 115
- **WHEN** refreshes succeed after the change is deployed
- **THEN** seasons 108 to 113 are summarised, one per refresh, oldest first, and seasons 114 and 115 keep their hits

#### Scenario: An ended season not read yet

- **GIVEN** a guild whose newest stored seasons are 115 and 110, with 110 still waiting for its ended-season read
- **WHEN** refreshes succeed
- **THEN** season 110 keeps its hits until it is final and is no longer one of the two newest

### Requirement: A summary keeps what the season's figures need

A season's summary SHALL hold one row for each combination of these that has at least one hit:

- player
- difficulty
- set
- encounter index
- encounter type
- unit set
- damage type
- kill (the hit left its enemy at 0 HP)
- team (the hit's heroes and Machine of War, regardless of slot order)

Each row SHALL hold:

- the hit count
- the damage sum
- the highest single hit's damage and units (unit id, kind, position, power)
- the boss the encounter belongs to

A row SHALL identify its player as a stored hit does (the keyed hash and the last four characters of the Tacticus user id). It SHALL hold no time, HP or other per-hit value.

A summary built from a season's hits SHALL give the same counts and sums as the hits did, for every combination above.

A summarised or loaded season SHALL also keep its loops as the season's hits gave them (see `guild-raid-performance`): per loop, its boss, rarity and set, the hits on the boss and on each prime, each encounter's outcome, the bombs, the members who hit, the boss's remaining and maximum HP, and the first and last hit's time.

#### Scenario: Summarising keeps the counts

- **GIVEN** a season whose hits by player A on Legendary Mortarion at set 2 are battle hits of 120 and 80 (no kill) and one battle hit of 300 that killed it
- **WHEN** it is summarised
- **THEN** A has a row with 2 hits, damage 200 and max 120, and a kill row with 1 hit, damage 300 and max 300

#### Scenario: Summarising keeps each team

- **GIVEN** a season where player A hit Legendary Mortarion at set 2 twice with team X (90 and 120) and once with team Y (80), none a kill
- **WHEN** it is summarised
- **THEN** A has a team X row with 2 hits, damage 210, max 120 and the units of the 120 hit, and a team Y row with 1 hit, damage 80 and max 80

#### Scenario: Summarising keeps the loops

- **GIVEN** a season whose first Legendary Mortarion loop was killed by 6 boss hits from 3 members
- **WHEN** it is summarised
- **THEN** the season keeps that loop with 6 boss hits, the boss killed, 3 members and its first and last hit's time

### Requirement: A past season can be loaded as a summary

`POST guild/raid/seasons/{season}/load` SHALL read a past season from Tacticus with the guild's stored key, store its summary as a final season with detail `Summary`, and answer 200 with the season's `{ season, final, detail, startsAt, endsAt }`. A season that is already stored SHALL answer 200 with what is stored, without calling Tacticus.

It SHALL answer:

- 404 for an unprovisioned profile
- 409 `guildNotLinked` without a linked registered guild
- 403 `guildRaidAccessDenied` at raid access `None`
- 404 `guildRaidSeasonNotFound` for a season that is not listed `NotLoaded`

When Tacticus answers 404 or with no entries, nothing SHALL be stored, the answer SHALL be 404 `guildRaidSeasonNotFound`, and the season SHALL count toward the floor (see "The listing stops where Tacticus stops"). A response for another season, or one that cannot be read, SHALL store nothing and answer 502 `tacticusUnavailable`. Transient upstream failures SHALL answer 503 and store nothing.

Concurrent loads of the same season of a guild SHALL make at most one Tacticus request, and each caller SHALL receive its outcome. The endpoint SHALL be rate-limited as the other endpoints that call Tacticus are. Loading SHALL NOT change any stored season, the live observation, the ended season or the refresh cooldown.

Entries are mapped and skipped as an ended season's are (see `guild-raid-current-status`), and the summary is built from the mapped hits. The hits SHALL NOT be stored. The players found SHALL be recorded as guild players.

#### Scenario: Opening an older season

- **GIVEN** season 110 listed `NotLoaded`
- **WHEN** a Member loads it
- **THEN** Tacticus is called once, season 110 is stored with detail `Summary`, and its summary reads like any summarised season

#### Scenario: Already loaded

- **GIVEN** season 110 stored with detail `Summary`
- **WHEN** another Member loads it
- **THEN** the answer is 200 with detail `Summary` and Tacticus is not called

#### Scenario: Two Members open Tokens at once

- **WHEN** two Members load season 109 at the same time
- **THEN** Tacticus is called once and both receive season 109

#### Scenario: A season Tacticus no longer serves

- **WHEN** a Member loads season 104 and Tacticus answers 404
- **THEN** the answer is 404 `guildRaidSeasonNotFound` and nothing is stored

### Requirement: The history loads in one request

`POST guild/raid/seasons/load-history` SHALL load the guild's loadable seasons from Tacticus, newest first, one Tacticus request each and each as "A past season can be loaded as a summary" loads it, until the guild stores 12 seasons or none is left to load. It SHALL answer 200 with `{ loaded, notFound, failedAt, failureIssueCode }`:

- `loaded`: the seasons stored, newest first
- `notFound`: the seasons Tacticus no longer serves; they are skipped, and the first of them, the newest, counts toward the floor
- `failedAt` and `failureIssueCode`: the season whose read failed, and `guildRaidTokenRejected`, `tacticusUnavailable` (an unreadable answer) or `tacticusUnreachable`; the loading SHALL stop there and keep what it stored. Both are null when the loading finished.

It SHALL apply the access answers of the single-season load (404 unprovisioned, 409 `guildNotLinked`, 403 `guildRaidAccessDenied`), and answer 409 `guildRaidNotReady` only when there is a season to load and the guild has no stored key. With nothing to load it SHALL answer at once without calling Tacticus. A request SHALL count once toward the rate limit, however many seasons it loads.

#### Scenario: A new guild opens Tokens

- **GIVEN** a guild that stored only 115, where Tacticus no longer serves 113
- **WHEN** a Member loads the history
- **THEN** Tacticus is called for 114 down to 104, `loaded` is 114 and 112 down to 104, and `notFound` is 113

#### Scenario: Twelve stored seasons

- **GIVEN** a guild that stores 12 seasons
- **WHEN** a Member loads the history
- **THEN** the answer is 200 with nothing loaded and Tacticus is not called

#### Scenario: Tacticus fails partway

- **GIVEN** a guild that stored only 115, where Tacticus cannot be reached for 112
- **WHEN** a Member loads the history
- **THEN** `loaded` is 114 and 113, `failedAt` is 112 with `tacticusUnreachable`, and 114 and 113 stay stored

### Requirement: The listing stops where Tacticus stops

A guild's loadable past seasons SHALL be every season number not stored for the guild, below its newest stored season, and above its history floor, chosen from:

- the 11 numbers directly below the newest stored season, and
- any number below the newest stored season in the seasons Tacticus was recorded to serve for the guild (see `guild-member-verification`).

The recorded list SHALL NOT narrow the 11: Tacticus serves seasons its list leaves out.

A season that answered 404 to three loads, or answered with no entries, SHALL set the guild's history floor to that number, and no season at or below the floor SHALL be listed or loaded again. A guild with no stored season SHALL have no loadable seasons. A history load SHALL count only its first 404 toward the floor, so seasons Tacticus no longer serves in a row set the floor after three history loads.

#### Scenario: Several seasons in a row are gone
- **WHEN** Tacticus answers 404 for 106, 105 and 104, and a Member loads the history three times
- **THEN** each load counts 106, the third sets the floor at 106, and 106, 105 and 104 are no longer listed or loaded

#### Scenario: A short recorded list

- **GIVEN** a guild that stored only 115, whose recorded served seasons are 114 and 115
- **WHEN** a caller reads the summary of season 115
- **THEN** `seasons` lists 115 as `Full`, and 114 down to 104 as `NotLoaded`

#### Scenario: The recorded list reaches further back

- **GIVEN** a guild that stored only 115, whose recorded served seasons are 100 and 115
- **THEN** seasons 114 down to 104, and 100, are `NotLoaded`

#### Scenario: Without a list

- **GIVEN** a guild that stored only 115, with no recorded served seasons
- **THEN** seasons 114 down to 104 are `NotLoaded`

#### Scenario: Below the floor

- **GIVEN** a load of season 107 answered with no entries
- **THEN** seasons 107 and below are no longer listed
