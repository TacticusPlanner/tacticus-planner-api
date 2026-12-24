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

### Requirement: A Guild War section syncs the live war

`POST link/sync` SHALL accept a `guildWar` section (shape in the contract) with unit ids and numbers only, never player ids or names. It SHALL write the war that has its `gameWarId` (the game's `liveEventId`). The war SHALL take the section's season and level and keep `gameWarId`, `endsOn`, tokens used (the season's attempts minus `tokensLeft`), `usedUnitIds` and the sync time, under the profile lock. A sync whose only section is the war SHALL leave the overrides and their revision alone.

#### Scenario: First sync of a war

- **WHEN** a profile with no war syncs `guild_war_20261211_0140` with 7 of 10 tokens left and 3 used units
- **THEN** `GET guild-wars/current` returns a war started at `startsOn` with `tokensUsed` 3, those 3 units deployed and `sync.gameWarId` `guild_war_20261211_0140`

### Requirement: A war logged by hand is adopted

When no war has the section's `gameWarId`, the section SHALL write the current war if it has no game id, started no earlier than 2 days before `startsOn` and no later than `endsOn`, and has no attack from before `startsOn`. A war of another season SHALL be adopted only when the section's season has every attack's zone, and its attacks SHALL lose the buffs and board that season lacks.

#### Scenario: Started during prep

- **WHEN** a profile started a war by hand during the war's prep and logged a win, then syncs the war
- **THEN** that war gets the game id and keeps its attack

### Requirement: A new game war ends the current one

When no war has the section's `gameWarId` and the current war can't be adopted, the section SHALL end the current war and start the game's war at `startsOn`. A current war that started after `endsOn` SHALL NOT be ended: the section then writes nothing.

#### Scenario: The next war

- **WHEN** a profile whose current war is `guild_war_A` syncs `guild_war_B`
- **THEN** `guild_war_A` ends and `guild_war_B` is current

### Requirement: An empty war gives way to the game's live war

When the war with the section's `gameWarId` has ended while `endsOn` is still ahead and tokens are left, and the current war has no game id and no attack, the section SHALL delete the current war and make the game's war current again. A current war with an attack SHALL stay current.

#### Scenario: Start new war pressed during the war

- **WHEN** a profile synced `guild_war_A`, pressed Start new war while it runs, logged nothing and syncs `guild_war_A` again
- **THEN** `guild_war_A` is current again with the new counts, and the empty war is gone

### Requirement: Attacks from the file are upserted

Each entry of `attacks` SHALL update the war's attack with the same `key`. Else it SHALL update an attack sharing a lineup unit, whatever its zone, cell or result, since a unit attacks once per war (matched for every entry first). Else, only when either lineup is empty, it SHALL update a hand-logged attack on the same zone (in the same cell or none) and slot with the same result or none. Else it SHALL create an attack. These attacks SHALL be served with `source: "link"`.

#### Scenario: A hand-logged win is not duplicated

- **WHEN** a profile logged a win on Armoury slot 3 with `ultraCalgar` and syncs a win on Armoury slot 3 whose lineup holds `ultraCalgar`
- **THEN** the war has one attack, served with `source: "link"`

#### Scenario: Units before slots

- **WHEN** a profile logged a win on Armoury slot 3 with `ultraTitus` and syncs wins on both halves' slot 3, with `ultraCalgar` and with `ultraTitus`
- **THEN** the logged attack is the `ultraTitus` win and a new attack holds `ultraCalgar`

#### Scenario: A win logged on the wrong zone

- **WHEN** a profile logged a loss on Bunker1 slot 1 with `ultraCalgar` and syncs a win on Armoury slot 3 whose lineup holds `ultraCalgar`
- **THEN** the war has one attack, a win on Armoury slot 3, and it can still be edited

### Requirement: An attack takes the file's target and enemy

An attack from the file SHALL take its zone, slot, cell, result and the rarity cap of its slot, and the enemy: each unit's rarity from its progression, a killed unit's Health as 0 of its maximum, the season's buffs with their counts, and the board when the season's pool holds it. An entry whose zone or slot the season lacks at the level SHALL be skipped and counted; unknown units, buffs and boards SHALL be left out.

#### Scenario: An unknown zone

- **WHEN** a section holds a win on Armoury and one on a zone the season lacks
- **THEN** the section reports `written: 1`, `skipped: 1`

### Requirement: A kill an earlier attack made is not this attack's

A defender that an earlier attack of the war on the same zone (in the same cell, when both are noted) and slot killed SHALL be `killedEarlier` on a later attack from the file, also when the file marks it killed. A unit noted `killedEarlier` SHALL stay so.

#### Scenario: A win after a loss

- **WHEN** a profile syncs a loss on Armoury slot 3 that killed `ultraCalgar`, and a later win on that slot where both defenders are dead
- **THEN** the win shows `ultraCalgar` as `killedEarlier` and `ultraTitus` as `killed`

### Requirement: Enemy notes the file lacks stay

An update from the file SHALL keep the enemy details it has no value for: the noted state and Health of a unit it shows alive, and the noted units, buffs or board when it has none.

#### Scenario: A damaged defender

- **WHEN** a profile logged a loss noting `ultraCalgar` damaged to 1200 of 5000, then syncs that loss where `ultraCalgar` survived
- **THEN** `ultraCalgar` is still damaged to 1200 of 5000, with the file's rarity

### Requirement: Hand-logged lineups and notes stay

The file's lineup, lost units and time SHALL fill an attack with no lineup and follow the file while the lineup came from it. A lineup the player logged, or saved with an attack update, SHALL stay as it is on every later sync. Notes SHALL stay. Hand-logged writes SHALL keep their rules.

#### Scenario: A later file updates the same attack

- **WHEN** a profile syncs a win with no lineup, then a newer file where the battle log has its lineup
- **THEN** the same attack now holds that lineup and its lost units

#### Scenario: A logged lineup outlives later files

- **WHEN** a profile logged a win with `ultraCalgar` at level 40, then syncs two files showing that win with other units
- **THEN** the attack still holds `ultraCalgar` at level 40

### Requirement: A found attack may keep no lineup

An update of an attack the file found SHALL accept no characters, since its battle may have left the file's log before the player saw the lineup. Every other attack SHALL keep 1 to 5 characters, else 400.

#### Scenario: A note on a win without its lineup

- **WHEN** a profile adds a note to a synced win that has no lineup, and saves a hand-logged attack with no characters
- **THEN** the note is saved, and the hand-logged attack answers 400

### Requirement: A sync keeps the revisions it does not change

A sync SHALL change an attack's revision only when it changes that attack, and the war's only when it changes the season or level: the synced counts SHALL NOT change the war's revision.

#### Scenario: Only the counts changed

- **WHEN** a newer file changes only the tokens left and used units
- **THEN** the war and its attacks keep their revisions

### Requirement: Synced counts are served on the war

`GuildWarResponse` SHALL carry `sync` (`gameWarId`, `endsAt`, `tokensUsed`, `usedUnitIds`, `syncedAt`), null for a war never synced. `tokensUsed` SHALL be the larger of the attack count and the synced count, and `deployedUnitIds` SHALL list the attacks' units, then the synced units no attack holds.

#### Scenario: More tokens than logged attacks

- **WHEN** the file says 5 tokens were used and the war has 2 attacks
- **THEN** `tokensUsed` is 5

### Requirement: The Guild War section follows the section rules

The `guildWar` section SHALL report `unchanged` and `olderThanLastSync` like the other sections and appear as `guildWar` in `GET link/sync`. A season or level the catalog does not serve SHALL write nothing, report every attack skipped, and not be recorded. A malformed section (a result other than `won` or `lost`, a cell, slot, progression or rank out of range, duplicate keys, units or buffs) SHALL be rejected with 400.

#### Scenario: An unknown season

- **WHEN** a profile with no war syncs a section naming a season the catalog lacks
- **THEN** the section reports `written: 0` and every attack skipped, the profile has no war, and `GET link/sync` answers 204

### Requirement: A new battlefield level skips only the war

Any battlefield level from 0 up SHALL pass the shape check: a level the season lacks skips the war like an unknown season, and the other sections are still written.

#### Scenario: A new battlefield level

- **WHEN** a profile syncs a war at level 6, which the catalog lacks, with an Onslaught section
- **THEN** the war section reports every attack skipped and the Onslaught section is written
