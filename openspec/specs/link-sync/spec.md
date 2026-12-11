# link-sync Specification

## Purpose

Write the Incursion, regular campaign and Onslaught progress that the web app reads from the game's progress file (through Tacticus Planner Link or an upload) into the profile's player data overrides, and record each sync.

## Requirements

### Requirement: A Link sync takes parsed game-file sections

`POST link/sync` SHALL require a signed-in profile and accept `contractVersion` (`1`), `source` (`link` or `upload`), an optional `linkVersion`, `fileWrittenAt` (the game file's write time) and `sections` with any of `incursion`, `campaigns` and `onslaught`, each carrying a `hash` (shapes in design.md). For each section sent, the API SHALL replace only the records that section covers, and SHALL bump the shared override `revision` when it writes anything.

#### Scenario: Only the sent sections change

- **WHEN** a profile with manual Onslaught progress syncs only an `incursion` section
- **THEN** its Onslaught progress is unchanged

### Requirement: Incursion stars replace the MoW's records

For each MoW in the `incursion` section, every `IncursionBattleProgressOverrides` record of that MoW SHALL be replaced by one record per level with stars. The record's `battleId` SHALL be the `battleId` of the catalog tier's run-map node `nodeIndex`, which must be a battle node.

#### Scenario: Other MoWs are kept

- **WHEN** a profile has manual `tauBroadside` tier 0 battle `1` at 1 star and `necroReanimator` tier 0 battle `2` at 2 stars, and syncs `tauBroadside` tier 0 with the node of battle `1` at 3 stars
- **THEN** `GET player-data-overrides/incursions-progress` returns `tauBroadside` tier 0 battle `1` at 3 stars and still `necroReanimator` tier 0 battle `2` at 2 stars

### Requirement: Campaign medals replace the regular campaign records

Every `BattleProgressOverrides` record of a battle in a regular campaign group (Standard, Mirror, Elite, EliteMirror) in the `campaigns` section SHALL be replaced. A battle SHALL get a record only when it differs from the default of 3 medals with Lightning Victory: `medals` = `stars` below 3, and `lightningVictory: false` when the battle has a Lightning Victory the section does not mark. Unplayed battles get no record.

#### Scenario: Campaign records stay sparse

- **WHEN** a profile syncs `campaign1` with battle index 0 at 3 stars with Lightning Victory, index 1 at 2 stars, index 2 at 3 stars without Lightning Victory on a battle that has one, and index 3 with no stars
- **THEN** `GET player-data-overrides/battle-progress` holds index 1 with 2 medals and index 2 with 3 medals and `lightningVictory: false`, and nothing for indices 0 and 3

#### Scenario: Campaign-event records are kept

- **WHEN** a profile with a manual record on a campaign-event battle syncs `campaigns`
- **THEN** the campaign-event record is unchanged

### Requirement: Onslaught position comes from the linear tier

Each listed alliance's Onslaught record SHALL be replaced by the sector at index `(t-1) / 3` of Stone, Iron, Bronze, Silver, Gold, Diamond, Adamantine and tier `(t-1) % 3 + 1`, where `t` is `highestUnlockedTier` (1–21). Alliances not listed SHALL be unchanged.

#### Scenario: Linear tier to sector and tier

- **WHEN** a profile syncs Imperial at highest unlocked tier 18 and Chaos at 19
- **THEN** `GET player-data-overrides/onslaught-progress` returns Imperial Diamond 3 and Chaos Adamantine 1, both `isSet: true`, and Xenos as before

### Requirement: Unknown ids are skipped, malformed values are rejected

Ids the catalog does not know (a MoW without a served Incursion, a tier or node it lacks, a node that is not a battle, a group that is not a regular campaign, a battle index the group lacks) SHALL be skipped and counted in that section's `skipped`; the rest of the section SHALL be written. A request with `contractVersion` other than 1, an unknown `source`, stars outside 1–3, a tier outside 1–21, an unknown alliance or a duplicate entry SHALL be rejected with 400 and SHALL change nothing.

#### Scenario: A MoW newer than the catalog

- **WHEN** the `incursion` section holds `tauBroadside` and `notYetInCatalog`
- **THEN** `tauBroadside` is written and the section reports `skipped: 1`

#### Scenario: Bad stars

- **WHEN** a campaign battle carries 4 stars
- **THEN** the API answers 400 and nothing is stored

### Requirement: Repeated and older files write nothing

Per section, the API SHALL store the hash, the game catalog version, file write time and sync time of its last write. A section whose `hash` and catalog version equal the stored ones SHALL report `unchanged`; a section whose request `fileWrittenAt` is older than the stored section's file write time SHALL report `olderThanLastSync`; neither SHALL write overrides. A `fileWrittenAt` later than the server's clock SHALL count as written now, so a wrong PC clock cannot block later files.

#### Scenario: Same file twice

- **WHEN** a profile syncs the same sections twice
- **THEN** the second response reports every section `unchanged` and the revision does not move

#### Scenario: Older file after a newer one

- **WHEN** a profile syncs a file written at 10:00 and then one written at 09:00
- **THEN** the second sync reports `olderThanLastSync` for every section it shares with the first, and writes nothing for them

#### Scenario: A newer catalog maps more

- **WHEN** a profile syncs the same section again after a catalog release
- **THEN** the section is written again, so records the old catalog skipped land

### Requirement: The sync response reports each section

The response SHALL carry, per section sent, `status` (`updated`, `unchanged` or `olderThanLastSync`), `written` and `skipped` counts, plus the override `revision` and `syncedAt`. When the overrides or the sync state change between read and save, the API SHALL apply the sync onto the fresh rows once more and answer 409 `concurrency` if they change again.

#### Scenario: Counts

- **WHEN** a profile syncs an `incursion` section with 12 levels with stars, one on a MoW the catalog lacks
- **THEN** the section reports `updated`, `written: 11`, `skipped: 1`

### Requirement: The last sync can be read and is purged with the account

The API SHALL keep one `link_sync_states` row per profile. `GET link/sync` SHALL return the profile's last sync that wrote something (`syncedAt`, `source`, `linkVersion`, `fileWrittenAt` and per section `hash`, `fileWrittenAt`, `syncedAt`), or 204 when the profile never synced. The `link_sync_states` row SHALL be deleted with its profile, so the account purge removes it.

#### Scenario: Never synced

- **WHEN** a profile that never synced calls GET
- **THEN** the API answers 204

#### Scenario: Account purge

- **WHEN** a profile that synced deletes its account
- **THEN** its `link_sync_states` row is gone
