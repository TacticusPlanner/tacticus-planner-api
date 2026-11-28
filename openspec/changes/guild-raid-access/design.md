## Context

See proposal.md for why. `guild-raid-members` (PR #262) leaves the pieces this builds on:

- `guild_raid_attacks` hold every stored hit by season, with the attacker's keyed hash, the last four characters of their Tacticus id, `Tier`, `Set`, `EncounterIndex`, `Difficulty` (the rarity), damage, HP and units with power.
- `guild_players` give each player a random id, an assigned name and a hash, for current and former members alike.
- `GuildClaimEvaluator.StateOf` gives a member's claim state; `GuildManagerAccess` gates leader-only writes.

V1 computes everything in the browser from raw hits for leaders, and sends keyless members a `GuildSeasonSummary` with anonymized rows. This change does the summary in the API for everyone and keeps raw hits for `WholeGuild` only.

`Tier` is confirmed as the upstream tier coordinate, not the rarity: rarity is `Difficulty`, and V1's "top two rarities" maps to it.

## Goals / Non-Goals

**Goals:** one gated source for Slices 5 and 6; one definition of each figure; nothing about another player below `WholeGuild` beyond what the guild's aggregates already show.

**Non-Goals:**
- Any web tab (Slices 5 and 6).
- Sharing readiness, which only Slice 6 computes; this change only stores the opt-out.
- History across seasons and token thresholds (Slice 6).
- Shared leaderboards between guilds (Slice 7).
- Caching or precomputing the summary.

## Decisions

### Levels as two columns on `guilds`

`raid_access_officer` and `raid_access_member`, strings with database defaults `WholeGuild` and `OwnAndAggregates`, so existing rows read the defaults without a backfill. Leaders and Co-Leaders have no column because their level cannot change.

*Alternatives:* a JSON settings object on the guild leaves no room for database defaults and hides the two values from queries; a table per role is heavier than two fixed roles need.

### One policy decides the effective level

`GuildRaidAccessPolicy.Effective(member, guild)` implements the table in the spec. `GuildProjection` uses it for `callerRaidAccess`, and both read endpoints call it first, so the three never disagree. The policy is a pure function and gets a unit test per role, claim state and level (4 roles × 3 states × 4 levels).

### `GuildAggregates` for unconfirmed claims

An unconfirmed claim can be someone else's account, so "own" figures would show them another player's hits. Such callers get the guild's aggregates only, and nothing at `None` or `Own`.

*Alternative:* treating pending as `None` hides even the guild's totals from a new member who just linked their account.

### `PUT guild/raid-access` without an expected revision

The guild's revision moves on every sync and roster refresh, so an expected revision would fail for reasons the leader cannot see. Two leaders changing the levels at once is rare, and the later write wins. A concurrency exception from a simultaneous sync answers 409 `concurrency`, as the claim endpoints do.

### The summary is computed in memory per request

One query loads the season's hits with their units, along with the guild's players and the current members' hashes. A season is at most about 30 players × 100 hits, so the computation is cheap. `SeasonSummaryCalculator` is a pure function over (hits, players, caller, level, filter), so it is easy to test against fixtures. The endpoint adds the level's cuts afterwards: the guild figures are computed once from every hit, and only the output is trimmed.

*Alternatives:* SQL aggregation would split one definition across C# and SQL; a stored summary would go stale with each refresh and would break the "nothing derived retained" rule.

### Enemy and lineup keys

- **Enemy:** `unitSetId` + `difficulty`, across loops, as V1 folds loops.
- **Loop:** V1's rule, on Legendary and Mythic hits only, in completion order: a new loop starts when the rarity goes back, or the set goes back within a rarity. Hits on lower rarities are left out of `loops` only. This replaces the catalog lookup planned earlier, so loops match V1's Loops tab.
- **Lineup:** the hero ids sorted ordinally, then the Machine of War id, joined with `|`.

### Boss × rarity pairs (amended after the Guild Performance V2 build handout)

The web's filter picks boss × rarity pairs, so `bosses` replaces `difficulties`. A pair is the main boss's `unitSetId` (the suffix-free catalog key) and a difficulty, and covers that boss's three encounters. A prime hit names the prime, not its boss, so the hit's boss comes from the season's catalog configuration (tier → set → the main-boss encounter's unit, suffix removed). When the catalog lacks the configuration, the boss is the `unitSetId` of a main-boss hit on the same difficulty and set. A hit with neither matches no pair, but still counts in `totals` and `loops`, which ignore the filter.

The default stays V1's live rule, now expressed as pairs: every boss fought at the two highest rarities with a main-boss hit. The echo lists the pairs used and `automatic`, so the web can say "Legendary + Mythic bosses" without recomputing. `availableBosses` lists every pair fought, for the picker's grid. The hits read takes the same filter, so the Damage table follows the shell.

*Alternative:* keeping `difficulties` beside `bosses` gives two ways to say the same thing and an intersection rule nobody needs.

### `Own` sees the guild's averages

The handout shows a member at `Own` their PI and the guild baseline. An average per enemy compares without revealing who hit what; counts, maxima, top hits and comps are guild totals and stay hidden. So at `Own`, `enemies` carries `averageDamage` only, `players` the caller's row with PI, and `totals`, `loops` and `comps` are null.

### Fixtures shared with the web

`tests/TacticusPlanner.Api.Tests/Fixtures/GuildRaidSummary/*.json` hold input hits, a filter, a level and the expected summary. The calculator test reads them all. The apps change pulls the same files at the pinned API commit, for any figure the web derives itself (Slice 5's damage-versus-average colors). One of the fixtures is the PI worked example from the spec.

### Readiness opt-out as a preference flag

`UserPreferences.GuildRaidHideReadiness = 1L << 2`, exposed as `GuildRaidHideReadiness`. The flag is "hide", so the default (off) shares, matching the bitmask's "absent is off" rule. No migration is needed.

### No `GET guild/raid/seasons`

The season list rides on the summary as `seasons`. The earlier review asked for no standalone seasons endpoint, and every screen that needs the list already loads a summary.

## Risks / Trade-offs

- [The top hits name nobody but still show lineups] → a lineup is shown below `WholeGuild` only when three players used it, the same threshold as `comps`.
- [A Member's own PI tells them roughly where they stand] → intended: that is what `OwnAndAggregates` means, and the guild chose it.
- [Departed members keep their access until the next sync (`guild-authority`)] → the daily roster refresh bounds it to about a day.
- [Summary cost grows with loops] → a ceiling test with 30 members and 3,000 hits keeps the command count and a time budget in check.
- [The automatic default depends on main-boss hits] → a season with no main-boss hit defaults to every pair fought, and the response echoes the pairs, so the web never guesses.
- [A prime hit whose boss the catalog and the season cannot name] → it matches no pair; with a known catalog configuration this cannot happen.

## Migration Plan

One migration, `AddGuildRaidAccess`, adds the two columns with defaults. It applies on startup. Rollback drops the columns, and every guild reads the defaults again.

## Open Questions

- Whether Slice 6's token thresholds need a per-player `tokens` figure in `players`. They can be added then without changing these shapes.
