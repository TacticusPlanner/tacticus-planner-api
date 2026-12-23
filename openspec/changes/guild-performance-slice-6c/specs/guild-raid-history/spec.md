## Purpose

Serves how each player's performance index moves from season to season for one filter, with the guild median beside it, computed from the guild's stored raid hits and limited by the caller's raid access level.

## ADDED Requirements

### Requirement: The history read returns PI per player per season

`GET guild/raid/history` SHALL accept the summary's `bosses`, `encounters`, `damage` and `kills` query parameters, with the same values, defaults and 400 answers (see `guild-raid-performance`). It SHALL NOT accept excluded players. It SHALL answer 200 with `{ seasons, players }`, SHALL read only stored data, and SHALL NOT call the Tacticus API or store anything it computes.

`seasons` SHALL hold the newest 12 seasons the guild stored, oldest first, each `{ season, final, startsAt, endsAt, matched, median, rankedPlayers }`:

- `startsAt` and `endsAt` are as in `guild-raid-performance`.
- `matched` is whether any hit of the season is in the filter.
- `median` is the median of every player's `pi` in that season: the middle value, or the mean of the two middle values. It is null when no player has one.
- `rankedPlayers` is how many players have a `pi` in that season.

Each entry of `players` SHALL be `{ player, cells }`, with one cell per entry of `seasons`, in the same order, each `{ pi, hits, rank }`:

- `pi` is the player's performance index as `guild-raid-performance` defines it, and `hits` their hits in the filter. Both are null when they have no hit in it. A missed season is never 0.
- `rank` is 1 plus the number of players with a higher `pi` that season, or null without a `pi`.

A row SHALL exist for every guild player with a `pi` in a served season, former members included, ordered by label, then by `playerId`. A guild with no stored season SHALL answer 200 with both lists empty.

#### Scenario: Worked example

- **GIVEN** a filter whose hits in season 114 are, on Legendary Mortarion, A 120, A 80 and B 100, and on Mythic Mortarion, A 300 and B 100
- **AND** season 115, where only B has hits in the filter
- **WHEN** a `WholeGuild` caller reads history
- **THEN** in 114 the guild averages are 100 and 200, A's `pi` is (1.2 + 0.8 + 1.5) ÷ 3 = 1.1667 with 3 hits and rank 1, and B's is (1.0 + 0.5) ÷ 2 = 0.75 with 2 hits and rank 2
- **AND** 114's `median` is (1.1667 + 0.75) ÷ 2 = 0.9583 and its `rankedPlayers` is 2
- **AND** A's cell for 115 has `pi`, `hits` and `rank` null, and B's `pi` there is 1.0

#### Scenario: More than 12 stored seasons

- **GIVEN** a guild that stored seasons 100 to 115
- **WHEN** a caller reads history
- **THEN** `seasons` lists 104 to 115

#### Scenario: Malformed filter

- **WHEN** a caller sends `bosses=Mortarion` without a rarity
- **THEN** the response is 400

### Requirement: The filter is resolved per season

Without `bosses`, each season SHALL use its own automatic pick, exactly as that season's summary does. With `bosses`, the same pairs SHALL apply to every season, and a season that never fought them SHALL have `matched` false. A `pi` SHALL equal the one the summary returns for that player, season and filter when no player is excluded.

#### Scenario: Same figure as the summary

- **WHEN** a Leader reads history and each season's summary with the same filter
- **THEN** every player's `pi` and `hits` are equal in both

#### Scenario: A boss the season never had

- **GIVEN** seasons 113 and 115, where only 115 fought Legendary Magnus
- **WHEN** a caller reads history with `bosses` set to that pair
- **THEN** 113 has `matched` false and a null `median`, and 115 has `matched` true

### Requirement: The history read follows the effective level

The response SHALL follow the caller's effective level (see `guild-raid-access`):

| Level | `players` | `rank`, `rankedPlayers` | `median` |
| --- | --- | --- | --- |
| `WholeGuild` | every row | present | present |
| `OwnAndAggregates`, `Own` | the caller's own row | null | present |
| `GuildAggregates` | empty | null | present |
| `None` | answers 403 `guildRaidAccessDenied` | | |

Every `pi` and `median` SHALL be computed over the whole guild's hits, whatever the level.

#### Scenario: Member

- **WHEN** a verified Member with the default levels reads history
- **THEN** `players` holds only their own row, with `rank` null, and each season carries the guild's `median`

#### Scenario: Unconfirmed member

- **GIVEN** a caller at `GuildAggregates`
- **WHEN** they read history
- **THEN** `players` is empty and `median` is present

### Requirement: The history read honours the hidden History page

A caller whose role the guild hides `history` from SHALL get 403 `guildRaidPageHidden`. Checks run in the order of the tokens read.

#### Scenario: Members cannot see History

- **GIVEN** a guild whose `hiddenPages.members` holds `history`
- **WHEN** a verified Member reads history
- **THEN** the response is 403 `guildRaidPageHidden`, and their summary read still answers 200
