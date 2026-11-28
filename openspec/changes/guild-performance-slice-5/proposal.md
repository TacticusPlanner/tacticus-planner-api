## Why

Slice 5 of the Guild Performance port builds the web shell and the Damage, Leaderboard and Loops tabs from the "Guild Performance V2 — build handout". Two things the handout needs are missing from `guild-raid-performance`: the web cannot open a page without already knowing a season number, and the Loops tab cannot show kill and skip outcomes, bombs, members or HP to anyone below `WholeGuild`, because only `WholeGuild` reads raw hits (handout API change 4).

## What Changes

- The `{season}` segment of the hits and summary reads also accepts `latest`: the newest season the guild stored. The response names the season it answered for, so the web learns the number from the first read.
- Each `loops` row gains, per loop and boss: the outcome of the boss and of each prime (`Killed`, `Alive`, `Skipped`, `NotStarted`), bombs, members, the boss's lowest remaining and maximum HP, and the completion times of the loop's first and last hit.
- `enemies` entries carry `bossId`, `set` and `encounterIndex`, `availableBosses` pairs carry `set`, and `enemies` come in fight order, so the web can order encounters and nest primes under their boss without a catalog lookup.
- The summary carries `overall`: the filter-wide hits, players, average, maximum and top hits behind the Damage tab's "All encounters" view.
- Season start and end dates (handout API change 2) are **not** added: the Tacticus API reports no season dates, only per-hit times. The handout already hides "day 9 of 14" until dates exist; Slice 5 does not need them.
- Leaderboard depth past 5 (handout API change 3) stays out; the web caps its stepper at 5.

## Capabilities

### New Capabilities
<!-- none -->

### Modified Capabilities
- `guild-raid-performance` (introduced by the in-flight `guild-raid-access` change): adds the `latest` season and the loop outcome fields.

## Impact

- **API**: the `{season}` path parameter becomes a string (a number or `latest`), and `GuildRaidLoopSummary` gains fields; `artifacts/openapi` changes accordingly. Neither read has shipped, so nothing released breaks.
- **Data**: no migration; every field is computed from stored hits at read time.
- **Builds on** `guild-raid-access` (stacked on `feat/guild-raid-access`).
- **Companion**: `tacticus-planner-apps` change `guild-performance-slice-5`: the Guild Performance shell and the Damage, Leaderboard and Loops tabs.
