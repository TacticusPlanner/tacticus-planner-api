# guild-raid-settings Specification

## Purpose
The guild-wide Guild Raid defaults that a guild's Leaders and Co-Leaders set for everyone (the first page and the hidden pages per role group, what the summary hides, and the default filters).

## Requirements

### Requirement: A guild has Guild Raid settings with defaults

Every registered guild SHALL have Guild Raid settings. While none are stored, the guild SHALL have these effective values:

| Field                      | Values                                                                                                        | Default        |
| -------------------------- | ------------------------------------------------------------------------------------------------------------- | -------------- |
| `firstPage.leaders`        | `overview`, `yourOverview`, `damage`, `leaderboard`, `loops`, `performance`, `history`, `tokens`, `readiness` | `overview`     |
| `firstPage.members`        | the same values                                                                                               | `yourOverview` |
| `hiddenPages.officers`     | a list of the same values except `yourOverview`, each once                                                    | `[]`           |
| `hiddenPages.members`      | the same                                                                                                      | `["overview"]` |
| `privacy.teamMinimumPlayers` | 1 to 10                                                                                                     | `3`            |
| `privacy.showNames`        | `true`, `false`                                                                                               | `false`        |
| `defaultFilter.bosses`     | `null` (the automatic pick) or a list of `{ bossId, difficulty }` pairs                                       | `null`         |
| `defaultFilter.encounters` | `Boss`, `Primes`, `All`                                                                                       | `All`          |
| `defaultFilter.damage`     | `Battle`, `Bomb`, `All`                                                                                       | `Battle`       |
| `defaultFilter.kills`      | `Exclude`, `Include`                                                                                          | `Exclude`      |

`firstPage.leaders` applies to Leaders, Co-Leaders and Officers; `firstPage.members` to Members. `hiddenPages` lists the pages Officers and Members do not see; Leaders and Co-Leaders see every page, and everyone sees Your overview. The API returns them in rail order; hiding a page from the nav and its route is the client's, and the reads the hidden pages share with visible ones stay open. Pages are stored by id whether or not the client has built them yet; choosing a fallback for a page it lacks is the client's. `privacy` decides what the summary hides below Whole guild (see `guild-raid-performance`): how many players must have used a team on an encounter before it shows, and whether others' top hits are named. The settings SHALL be deleted with the guild.

#### Scenario: New guild

- **GIVEN** a guild registered with no settings stored
- **WHEN** a linked member reads its settings
- **THEN** they read the defaults above, `revision` 0, and no last change

### Requirement: Linked members read the effective settings

`GET guild/raid/settings` SHALL answer 200 with `{ firstPage, hiddenPages, privacy, defaultFilter, revision, updatedAt, updatedBy }` to any caller linked to a registered guild, whatever their role, claim state or raid access level. `updatedAt` and `updatedBy` (the guild player who saved last, as `{ playerId, label }` with the label every guildmate already sees for that player) SHALL be `null` until the first save. It SHALL answer 404 when the caller's profile is not provisioned and 409 `guildNotLinked` when no registered guild is linked. It SHALL NOT call the Tacticus API.

#### Scenario: Member reads the leaders' choices

- **GIVEN** a guild whose leaders set `firstPage.members` to `loops`
- **WHEN** a pending Member reads `GET guild/raid/settings`
- **THEN** the response is 200 and `firstPage.members` is `loops`

### Requirement: Confirmed leaders replace the settings

`PUT guild/raid/settings` with `{ revision, firstPage, hiddenPages, privacy, defaultFilter }` SHALL replace the guild's settings, record the time and the caller's guild player as the last change, increase `revision`, and answer 200 with the stored settings. Only a verified Leader or Co-Leader SHALL write them. It SHALL answer:

- 400 when a field is missing or not one of its values, when a role group lists a hidden page twice or lists `yourOverview`, when `privacy.teamMinimumPlayers` is outside 1 to 10, when `defaultFilter.bosses` is an empty list or holds more than 40 pairs or a duplicate pair, or when a pair has a blank `bossId`; storing nothing;
- 403 `guildVerificationRequired` for any other caller, storing nothing;
- 404 when the caller's profile is not provisioned;
- 409 `guildNotLinked` when no registered guild is linked;
- 409 `concurrency` when `revision` is not the stored revision, storing nothing.

The raid access levels are part of the settings: `PUT guild/raid-access` moves the same `revision` (see `guild-raid-access`). A roster sync SHALL NOT change the revision or make a save fail.

A boss pair is not checked against the guild's stored seasons: it names a boss and a rarity, and a season without it simply matches nothing. A change SHALL apply to the next read.

#### Scenario: Leader saves

- **GIVEN** a verified Leader who read revision 3
- **WHEN** they send revision 3 with `firstPage.members` `damage` and Encounters `All`
- **THEN** the response is 200 with revision 4, `updatedBy` naming the Leader's player, and the next `GET guild/raid/settings` returns the same values

#### Scenario: Leader hides a page from Members

- **GIVEN** a verified Leader
- **WHEN** they save `hiddenPages.members` `["loops", "overview"]`
- **THEN** every linked member reads `hiddenPages.members` `["overview", "loops"]`, in rail order

#### Scenario: Your overview stays visible

- **GIVEN** a verified Leader
- **WHEN** they save `hiddenPages.members` `["yourOverview"]`
- **THEN** the response is 400 and nothing changes

#### Scenario: Leader shows names and every team

- **GIVEN** a verified Leader
- **WHEN** they save `privacy` `{ teamMinimumPlayers: 1, showNames: true }`
- **THEN** the next summary read by a `GuildAggregates` caller names others' top hits and carries every top hit's team

#### Scenario: Team minimum out of range

- **GIVEN** a verified Leader
- **WHEN** they save `privacy.teamMinimumPlayers` 0 or 11
- **THEN** the response is 400 and nothing is stored

#### Scenario: Two leaders save the same revision

- **GIVEN** two verified Leaders who both read revision 3
- **WHEN** the first saves and then the second sends revision 3
- **THEN** the second gets 409 `concurrency` and the first one's values stay

#### Scenario: Officer tries to save

- **GIVEN** a verified Officer
- **WHEN** they send `PUT guild/raid/settings`
- **THEN** the response is 403 `guildVerificationRequired` and nothing changes

#### Scenario: A roster sync between read and save

- **GIVEN** a verified Leader who read the settings at revision 3
- **WHEN** the guild's roster syncs and the Leader then saves with revision 3
- **THEN** the response is 200 and the revision is 4

### Requirement: Settings go with the guild

Deleting a guild's registration SHALL delete its Guild Raid settings. Deleting an account SHALL NOT delete them: `updatedBy` names a guild player, which outlives the account as guild data does.

#### Scenario: Guild purge

- **GIVEN** a guild with settings
- **WHEN** a verified Leader deletes the guild's registration and the guild registers again
- **THEN** the new registration reads the default settings
