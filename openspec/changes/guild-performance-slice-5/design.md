## Context

`guild-raid-access` serves the hits and summary reads; this change fills two gaps the Slice 5 web build found in them. Hits are stored per season with `RemainingHp`, `MaximumHp`, `DamageType`, `EncounterIndex`, `CompletedAt` and the attacker, for live and captured past seasons alike, so every new figure is computable from stored data. No catalog dataset changes, so the public manifest and its snapshot are untouched.

## Goals / Non-Goals

**Goals:** open Guild Performance without a season number; give every level that sees `loops` the outcomes, bombs, members and HP the Loops tab and its boss dialog show.

**Non-Goals:** season dates (no source); leaderboard depth past 5; Raid settings, history and readiness reads (later slices).

## Decisions

### `latest` instead of a seasons endpoint

`guild-raid-access` decided against `GET guild/raid/seasons`. Accepting `latest` in the existing path keeps that decision and costs the web one read on first visit: it reads `latest`, learns `season` and `seasons`, and puts the number in the URL. The path parameter becomes a string bound by the shared filter request, parsed as an integer or `latest`; anything else is a 400 from the same validation that rejects a malformed boss pick.

*Alternative:* defaulting a missing segment needs a second route shape and hides which season answered.

### Outcomes from the loop's own hits

The loop builder already walks Legendary and Mythic hits in completion order and keys rows by (loop, difficulty, set). Each row's accumulator gains the per-encounter kill and hit flags, the bomb count, a player set, the boss's lowest remaining and highest maximum HP, and the first and last completion times. `Skipped` needs the boss's hit flag, so outcomes are resolved when the row is emitted, not per hit.

V1 hides outcomes for past seasons because its history kept only aggregates. V2 stores raw hits with HP for past seasons too, so outcomes are always present and the handout's "final season without outcomes" mode never occurs; the web drops that mode.

### Fight order and `overall` from the existing grouping

The calculator already knows each hit's boss (`GuildRaidBosses.BossOf`) and its set and encounter index. An enemy takes the lowest set and encounter index among its hits and the boss of that set; `availableBosses` take the lowest set too. `overall` reuses the enemy figure builder over the whole filtered list, so its per-level trimming is the same code path as each enemy's.

*Alternative:* letting the web order encounters from the catalog's season configuration would need the config id in the response and duplicate the boss resolution the API already does.

### Contract

`GuildRaidLoopSummary` gains the fields in the spec. `GuildRaidLoopOutcome` is a new PascalCase enum. The summary's `season` already exists and the hits response already carries `season`. `artifacts/openapi` changes: the path parameter type, the loop fields, the enum.

No migration: nothing new is stored.

### Companion

`tacticus-planner-apps` change `guild-performance-slice-5` shares the hits and summary reads; it reads `latest` on first visit and the loop fields in its Loops tab.

## Risks / Trade-offs

- [A bomb that kills counts as `Killed`] → intended: the encounter is dead either way, and the bomb shows in `bombs`.
- [`bossMaximumHp` comes from hits, so a boss nobody hit has none] → the web shows "—" and leaves efficiency out for that row, as the spec's null says.
- [Season dates stay unknown] → "days per loop" uses the loops' `firstHitAt` and `lastHitAt`, which is what V1 did.

## Migration Plan

None. Deploys with the web change; both reads are unreleased.

## Open Questions

None.
