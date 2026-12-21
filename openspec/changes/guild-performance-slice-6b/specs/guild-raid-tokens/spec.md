## Purpose

Serves the Guild Raid Tokens page: how many raid tokens and bombs each player spent in each recent season, computed from the guild's stored hits and limited by the caller's raid access level and the guild's hidden pages.

## ADDED Requirements

### Requirement: The tokens read counts tokens and bombs per player per season

`GET guild/raid/tokens` SHALL answer 200 with `{ seasons, players, guild }`. It SHALL read only stored data and SHALL NOT call the Tacticus API. Nothing it computes SHALL be stored.

Assumptions:

- One battle hit (`damageType` `Battle`) spends one token, a killing blow included.
- A bomb hit (`damageType` `Bomb`) spends no token and counts as one bomb.
- Every hit of a season the guild stored is stored, so the counts are complete for a final season and complete so far for the live one.

`seasons` SHALL hold the newest 12 seasons the guild stored, oldest first, each `{ season, final, startsAt, endsAt, tokenDays, tokensPerSeason }`:

- `startsAt` and `endsAt` are as in `guild-raid-performance`.
- `tokenDays` is the number of days of tokens a season gets: the `guild-raid-season` definition's `recurrence.intervalDays` (14), or null when the catalog cannot place the season. Attacks can only be made in the 13 days from `startsAt` to `endsAt`, but tokens keep regenerating through the whole 14-day cycle. The tokens made on the day between two seasons are spent in the next one, so a season's tokens come from its play days plus the break day before it.
- `tokensPerSeason` is the guild's current `tokens` setting (see `guild-raid-settings`) applied to that season: `perSeason` in `Fixed` mode, and in `PerDay` mode `perDay` × `tokenDays`, or `perSeason` when `tokenDays` is null. The live season SHALL be the newest entry of `seasons`, when it is not `final`; otherwise there is none. An older entry that is not `final` (its last read failed) is never live.

Each entry of `players` SHALL be `{ player, cells, averageTokens, averageBombs }`:

- `player` is the guild player reference every raid read uses.
- `cells` has one entry per entry of `seasons`, in the same order. An entry is `{ tokens, bombs }`, the player's battle hits and bomb hits in that season. Both are null when the player has no hit in it (an empty cell). The entry itself is never null, so the generated client types every entry as present.
- There is one exception to the empty-cell rule. In the live season, a player on the guild's current roster with no hit there SHALL read `{ tokens: 0, bombs: 0 }`, because they are in the guild now. An empty cell therefore means "no hit recorded": the player was not in the guild, or was and never attacked. No membership history is stored to tell these apart.
- `averageTokens` and `averageBombs` are the mean of the player's non-empty cells over final seasons, or null when they have none.

A row SHALL exist for every guild player with a hit in a served season and for every current roster member. Rows are ordered by label, then by `playerId`.

`guild` SHALL be `{ cells, averageTokens, averageBombs }`:

- `cells[i]` is the mean `tokens` and the mean `bombs` over every player's non-empty cell in season `i`; both are null when no player has one.
- `averageTokens` and `averageBombs` are the mean of the non-empty `guild.cells` over final seasons, or null.
- It SHALL be computed over every player, whatever the caller's level, and it carries no player count.

A guild with no stored season SHALL answer 200 with `seasons`, `players` and `guild.cells` empty.

#### Scenario: Worked example

- **GIVEN** a guild with the default tokens settings and stored seasons 113 (final), 114 (final) and 115 (live)
- **AND** player A with 28 battle hits and 3 bombs in 113, 24 battle hits (one a killing blow) and 2 bombs in 114, and 12 battle hits and 1 bomb so far in 115
- **AND** player B, a current member, with 20 battle hits and 1 bomb in 114 and no hit in 113 or 115
- **AND** player C, who left, with 22 battle hits in 113 and no hit after
- **WHEN** a `WholeGuild` caller reads `GET guild/raid/tokens`
- **THEN** `seasons` lists 113, 114 and 115 in that order, each with `tokenDays` 14 and `tokensPerSeason` 28
- **AND** A's `cells` are `{28, 3}`, `{24, 2}`, `{12, 1}`, with `averageTokens` (28 + 24) ÷ 2 = 26 and `averageBombs` (3 + 2) ÷ 2 = 2.5
- **AND** B's `cells` are empty, `{20, 1}`, `{0, 0}`, with `averageTokens` 20 and `averageBombs` 1
- **AND** C's `cells` are `{22, 0}`, empty, empty, with `averageTokens` 22 and `averageBombs` 0
- **AND** `guild.cells` are 113 `{(28 + 22) ÷ 2 = 25, (3 + 0) ÷ 2 = 1.5}`, 114 `{(24 + 20) ÷ 2 = 22, (2 + 1) ÷ 2 = 1.5}` and 115 `{(12 + 0) ÷ 2 = 6, (1 + 0) ÷ 2 = 0.5}`
- **AND** `guild.averageTokens` is (25 + 22) ÷ 2 = 23.5, from the final seasons only

#### Scenario: More than 12 stored seasons

- **GIVEN** a guild that stored seasons 100 to 115
- **WHEN** any allowed caller reads tokens
- **THEN** `seasons` lists 104 to 115

#### Scenario: Per-day tokens

- **GIVEN** a guild whose `tokens` setting is `PerDay` with `perDay` 2, and a season from 2026-12-02T10:00Z to 2026-12-15T10:00Z (13 play days in a 14-day cycle)
- **WHEN** any allowed caller reads tokens
- **THEN** that season's `tokenDays` is 14 and its `tokensPerSeason` is 2 × 14 = 28

#### Scenario: No season stored

- **GIVEN** a registered guild with no stored season
- **WHEN** a verified Member reads tokens
- **THEN** the response is 200 with empty `seasons`, `players` and `guild.cells`

### Requirement: The tokens read follows the effective level

The rows returned SHALL follow the caller's effective level (see `guild-raid-access`):

| Level | `players` | `guild` |
| --- | --- | --- |
| `WholeGuild` | every row | the guild row |
| `OwnAndAggregates` | the caller's own row | the guild row |
| `Own` | the caller's own row | the guild row |
| `GuildAggregates` | empty | the guild row |
| `None` | answers 403 `guildRaidAccessDenied` | |

The caller's own row is the row whose player has the caller's Tacticus user id hash. When there is no such row, `players` is empty. `player.isCaller` SHALL be true on it.

#### Scenario: Member

- **GIVEN** a verified Member of a guild with the default levels
- **WHEN** they read tokens
- **THEN** `players` holds only their own row, and `guild` holds the averages over every player

#### Scenario: Unconfirmed member

- **GIVEN** a Member waiting for confirmation (`GuildAggregates`)
- **WHEN** they read tokens
- **THEN** `players` is empty and `guild` is present

#### Scenario: No access

- **GIVEN** a Member whose level is `None`
- **WHEN** they read tokens
- **THEN** the response is 403 `guildRaidAccessDenied`

### Requirement: The tokens read honours the hidden Tokens page

Tokens is the only page that uses this read, so a caller whose role the guild hides Tokens from (`hiddenPages`, see `guild-raid-settings`) SHALL get 403 `guildRaidPageHidden`. Leaders and Co-Leaders see every page. Checks run in this order:

1. 404 when the profile is not provisioned.
2. 409 `guildNotLinked` without a linked registered guild.
3. 403 `guildRaidAccessDenied` at `None`.
4. 403 `guildRaidPageHidden`.

A change to `hiddenPages` SHALL apply to the next read. The summary and hits reads SHALL stay open whatever `hiddenPages` holds.

#### Scenario: Members cannot see Tokens

- **GIVEN** a guild whose `hiddenPages.members` holds `tokens`
- **WHEN** a verified Member reads tokens
- **THEN** the response is 403 `guildRaidPageHidden`, and their summary read still answers 200

#### Scenario: Leader

- **GIVEN** the same guild
- **WHEN** a verified Co-Leader reads tokens
- **THEN** the response is 200 with every row
