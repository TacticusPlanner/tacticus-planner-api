## Context

Severyn and Claude planned Link on 2026-12-10 (plan doc "Tacticus Planner Link: plan", ADR 0012 in `tacticus-planner-docs`). The web app parses the file in the browser and sends ids, indices and numbers only; the API owns every mapping to planner ids. A real file (2026-12-10) was checked for the three sections.

## Decisions

### File shape the web app maps from (for reference)

- Incursion: `liveEvents.liveEvents[].components[]` with `type == "MowEvent"`, `eventProgress[]`: `unitId`, `tiers[i]` (`tier` absent means 0) with `levelsV2` keyed by **run-map node index** (`{ stars?, lightningVictory? }`, `{}` = visited, no stars). Only present while an Incursion event runs.
- Campaigns: `campaigns.data.{Standard,Mirror,Elite,EliteMirror}.<groupId>.campaignLevels[i]` (`i` = the catalog `BattleIndex`) with `stars` (1–3, absent = not played) and `lightningVictory` (true or absent).
- Onslaught: `onslaught.data.{Imperial,Xenos,Chaos}.battlesWonProgress` keyed by the game's linear tier `1..21` (`unlocked`, `victories`).

### Mapping

- Incursion `(mowId, tierIndex, nodeIndex)` → the catalog tier's `Nodes[nodeIndex]`, which must be a `battle` node; its `BattleId` is the override's `battleId`. Levels without stars are skipped.
- Campaign `(groupId, battleIndex)` → the catalog battle with that `CampaignGroupId` and `BattleIndex`. Only groups whose type is Standard, Mirror, Elite or EliteMirror are accepted. A record is written only when it differs from today's default (3 medals, Lightning Victory achieved wherever the battle has one): `medals = stars` when below 3, and `lightningVictory = false` when the battle has a Lightning Victory condition and the file does not mark it. Unplayed battles get no record.
- Onslaught: the alliance's highest unlocked linear tier `t` (1–21) → sector `Stone, Iron, Bronze, Silver, Gold, Diamond, Adamantine` at index `(t-1) / 3` and tier `(t-1) % 3 + 1`. Tier 4 ("sector complete") is never derived; the next sector's tier 1 is unlocked instead.

### Replace, not merge

For each section sent, the API deletes the existing records that section covers (every record of a MoW in the section; every `BattleProgressOverrides` record whose battle belongs to a group in the section; the alliance's Onslaught record) and adds the mapped ones. Records outside the section are untouched. This keeps "the file wins" simple and lets a later manual edit stand until the next sync.

### Dedupe and order

`link_sync_states.sections` stores, per section, the hash the client computed over its canonical JSON, the file write time and the sync time. Same hash → `unchanged`. `fileWrittenAt` older than the stored one → `olderThanLastSync`. The client sends `fileWrittenAt` from Link's status or the uploaded file's last-modified time.

### Concurrency

A sync reads the override row, applies the sections and saves with the existing revision check; on a concurrency conflict it reloads and retries once, then answers 409 `concurrency`. The client never sends a revision: a sync is a server-side merge onto the latest row.

## Risks

- A game patch can rename fields; the web app skips a section that fails its schema, so the API only ever sees validated shapes. Ids the catalog does not know yet (a new MoW or campaign before the datamine bump) are skipped and counted in the section's `skipped`; the rest of the section is written. Malformed values (stars outside 1–3, a tier outside 1–21, an unknown alliance) reject the whole request with 400.
