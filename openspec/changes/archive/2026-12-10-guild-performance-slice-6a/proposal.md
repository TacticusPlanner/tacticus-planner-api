## Why

Slice 6a of the Guild Performance port (apps #926) builds the Performance and Your overview pages from the "Guild Performance V2 — build handout". The summary read already returns each player's PI, hits, damage, average and max, per player and per encounter, and the guild's averages, which covers almost all of both pages. Two things are missing:

- **Exclude players** on Performance. In V1, excluding a player drops their hits before anything is calculated, so the guild average and everyone's PI move. The web cannot recompute PI from the summary, so the API has to apply the exclusion.
- **Bombs** on Your overview ("16 + 3 bombs"). With the default `Battle` damage filter, a player row counts no bombs, and `totals` is season-wide and guild-wide.

## What Changes

- The filter shared by the hits and summary reads gains `excludedPlayers`: guild player ids whose hits are dropped before any figure is computed. Only a `WholeGuild` caller may send it; below `WholeGuild` a non-empty list answers 400, so no one can learn another player's damage by excluding them and watching the average move. The applied filter echoes the list.
- Each `players` row gains `bombs`: the player's bomb hits in the filter's boss pick and encounters, whatever the damage and kills filters.
- Nothing else changes: `totals`, `loops` and `availableBosses` stay season-wide, and the automatic boss pick ignores the exclusion.

## Capabilities

### New Capabilities
<!-- none -->

### Modified Capabilities
- `guild-raid-performance`: the filter gains `excludedPlayers`; player rows gain `bombs`.

## Impact

- **API**: `GuildRaidFilterRequest` gains a query parameter, `GuildRaidSummaryFilter` and `GuildRaidPlayerFigures` gain a field each; `artifacts/openapi` changes. Additive only: the deployed web sends no `excludedPlayers` and ignores `bombs`.
- **Data**: no migration; both are computed from stored hits at read time.
- **Companion**: `tacticus-planner-apps` change `guild-performance-slice-6a`: the Performance and Your overview pages.
