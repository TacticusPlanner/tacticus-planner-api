## Context

The summary calculator filters a season's stored hits with `Matcher` (boss pick, encounters, damage, kills), computes enemy averages over the filtered list, and builds player rows, `overall`, `enemies` and `comps` from it; `totals` and `loops` read every hit. The hits read uses the same matcher. No catalog dataset changes, so the public manifest and its snapshot are untouched.

## Goals / Non-Goals

**Goals:** let Performance's Exclude players recompute the baseline like V1; give Your overview the caller's bomb count.

**Non-Goals:** season dates, readiness and history reads (6b and 6c); a player filter on the hits read (the web filters the hits it already has).

## Decisions

### Exclusion is part of the shared filter

`excludedPlayers` goes on `GuildRaidFilterRequest`, so both reads take it and the hits a page shows always match the averages it compares them with. The matcher gains a player test, applied with the other predicates, so every filtered section sees the same list. `totals` and `loops` keep reading every hit, as they ignore the filter today; the automatic pick stays computed over every hit, so excluding a player never changes which bosses are picked.

Ids are guild player ids (`GuildRaidPlayerRef.playerId`, a UUID), the only player identifier a response exposes. They resolve to stored attackers through the same player map the reads already build.

*Alternative:* excluding in the web only (hiding rows) — rejected by the user: PI must stay "the summary's PI for the same filter", and V1 recomputes.

### Whole guild only, enforced with 400

Below `WholeGuild` the caller sees guild averages but not others' damage. Excluding one player and reading the average again would reveal that player's damage, so the API refuses any non-empty list from those levels instead of ignoring it: a silent ignore would show figures that don't match the request. The web never offers the control below `WholeGuild` and drops the URL value there.

### `bombs` from a second, looser match

A row's `bombs` counts the player's bomb hits that pass the boss pick, encounters and exclusion but not the damage and kills predicates. The calculator matches each hit twice (full filter for the figures, loose filter for bombs) in the same pass; a player row still exists only for a player with hits in the full filter.

### Contract

`GuildRaidSummaryFilter` gains `ExcludedPlayers` (sorted, distinct); `GuildRaidPlayerFigures` gains `Bombs`. `artifacts/openapi` gains the query parameter and the two fields, regenerated under the en-US culture hook.

No migration: nothing new is stored.

### Companion

`tacticus-planner-apps` change `guild-performance-slice-6a` sends `excludedPlayers` from Performance at Whole guild and reads `bombs` on Your overview.

## Risks / Trade-offs

- [A shared Performance link with exclusions, opened by a member] → the web strips `excludedPlayers` below Whole guild before reading, so the member never sees the 400.
- [Long exclusion lists in the query string] → a guild has at most 30 players; 30 UUIDs fit in any URL limit.

## Migration Plan

None. Additive; deploys before the web change.

## Open Questions

None.
