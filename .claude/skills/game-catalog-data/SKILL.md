---
name: game-catalog-data
description: How the server-side Game Catalog is structured — raw datasets compiled at build time (TacticusPlanner.GameCatalog.Compiler) into served datasets, hashing/manifest, the runtime that embeds the compiled catalog (TacticusPlanner.GameCatalog), the non-obvious data conventions (drop-chances, difficulty enums, LRE filters and the LRE split, equipment cost ladders), AND how to refresh it to a new in-game version (bump the pinned tacticus-planner-data-mines REF; V1 datamine for datasets not yet migrated). Use when adding/changing catalog data, the served projections, or bumping the game version.
---

# Game Catalog data

The Game Catalog is a **manifest-driven, server-side denormalized** dataset. Clients read
`/api/v1/game-catalog/manifest`, compare per-dataset hashes, and re-download only changed datasets. Raw
data lives as embedded JSON under `src/TacticusPlanner.GameCatalog.Compiler/Data/**`; the served surface is a small
set of consolidated, self-contained datasets computed **at build time** (reference tables inlined — the client
never joins). The served data carries only **structural/identity** fields: presentation is the client's job
(no `icon`/`roundIcon`/`iconId`/`wikiLink` on served records — the client derives icons and links from ids).
Raw `Data/**` records may still carry extra fields the models don't bind (`icon`, `wikiLink`, `iconId` on LRE
restrictions); these are silently ignored on deserialize.

## Pipeline (where things live — read the code for current values, not this file)

- **Three projects** — `TacticusPlanner.GameCatalog.Models` (every record type, `GameCatalogDatasets`, the hashing
  helpers, the events calendar projection), `TacticusPlanner.GameCatalog.Compiler` (the raw `Data/**`, datamine
  readers, denormalizers, validators; an exe) and `TacticusPlanner.GameCatalog` (the runtime the API references).
  The runtime's build runs the compiler (`CompileGameCatalog` target; only when the compiler's assemblies changed) and
  embeds its output under `compiled/`: `manifest.json` (release metadata + every dataset hash but the calendar's),
  `datasets/{key}.json` (every served payload but `events-calendar`) and `runtime.json` (`GameCatalogRuntimeData`).
  **Bad data fails `dotnet build`** (the compiler validates before it writes); "fails startup" / "fails the load"
  below means that. The API never runs a denormalizer or validator: `GameCatalogLoader.Load(asOf)` deserializes the
  compiled catalog and projects only the calendar (`GameCatalogEventsCalendar`), and the provider re-projects only
  the calendar when the UTC day changes. `CompiledGameCatalogTests` proves the runtime serves exactly what an
  in-process compilation serves. A new served dataset also needs its row in `GameCatalogServedViews` and
  `PropertiesByDataset`.

- **Release metadata** — the compiler's `Models/GameCatalogSourceRelease.cs`, carried to the runtime's `GameCatalogRelease` by the compiled manifest; all derived, nothing to bump: `Version` is `gameVersion` plus a
  short digest of every embedded data file (e.g. `1.43.157.2989+cd03e6b758ce`). The manifest's `gameVersion` is the pinned datamine's `raw/VERSION` (e.g.
  `1.43.157.2989`, refreshed by `scripts/pull-datamine.cs`), and its `schemaHash` is **derived**, never
  bumped: `Utils/GameCatalogContractHashing.cs` hashes the JSON contract of every served payload type (field
  names, types, nullability, enum members), so any shape change moves it on its own. A new value in a string
  field (e.g. a new mission `kind`) is not a shape change: only the dataset hash moves.
- **Dataset registry** — `Models/GameCatalogDatasets.cs`: the raw source keys (per-faction unit/npc lists,
  upgrade rarities, campaign-battle groups, plus single-file keys) and the
  `Served` list. Enumerate `GameCatalogDatasets.Served` for the authoritative set of served datasets.
- **Loading** — `GameCatalogCompiler.Compile()` reads, denormalizes, hashes and validates everything into the
  full `GameCatalogCompilation` (raw collections + served views; validators and catalog tests use it). The API reads
  the lean `GameCatalogSnapshot` from `GameCatalogLoader.Load()` (built from the compiled catalog): release metadata, the served views (`Views`), the calendar and `Runtime` (`GameCatalogRuntimeData`:
  event definitions/occurrences plus the few raw facts no view carries). An API feature reads a served view; add a
  raw fact to `GameCatalogRuntimeData` only when no view has it. Source files are discovered **by convention**: dataset key `foo-bar` → embedded `foo-bar.json`
  (matched by leaf filename, so subfolders don't matter). The csproj embeds `Data/**/*.json` by glob, so a
  new `{key}.json` only needs its key registered in `GameCatalogDatasets`. There is **no manifest file**.
  `Data/curated/` holds hand-kept data with no game source (event definitions/occurrences, horde-mode tiers,
  guild-raid meta, Blackstone prices, `enums.json`); it is only a folder, so the leaf-name lookup is unchanged.
- **Datamine source** — `Data/datamine/` holds byte-identical copies of `tacticus-planner-data-mines` `raw/`
  files (see **Datamine source** below). They are embedded as `datamine/<raw path>` and opened with
  `DatamineFiles.Open("gameconfig/items.json")`, never by the leaf-name convention.
- **Denormalization** — `Denormalization/*Denormalizer.cs` (`partial class GameCatalogDenormalizer`, one
  file per entity) builds the served views from the raw collections.
- **Validation** — `Validation/*.cs` (`partial class GameCatalogValidator`) runs at load; throws on any
  error (missing/empty dataset, duplicate id, missing required field, unresolved cross-reference). It runs
  over the **raw** snapshot collections, so reshaping the served *views* never breaks the cross-ref checks.
  `ManifestValidation` also requires every served dataset non-empty and that each `campaign-definitions` /
  `lres` `battleIds` resolves to a served battle. `ReferenceValidation` checks: character/mow rank-up &
  recipe upgrade ids, equipment `allowedUnits`, campaign `coreCharacters` & reward shard/upgrade ids,
  **and every LRE `battles.waves.enemies` id against the npc set**.
- **Hashing** — `Utils/GameCatalogHashing.cs`: per-dataset hash = canonical JSON (key-order-independent,
  array-order-sensitive) of the denormalized payload; `SourceHash` = hash of
  (version, schemaHash, gameVersion, all dataset hashes).
- **Endpoints** — `src/TacticusPlanner.Api/Features/GameCatalog/`. `ServedDatasetEndpoint<TPayload>` base
  → one endpoint per served entity; manifest in `GetGameCatalogManifestEndpoint`. All `AllowAnonymous()`.

## Served datasets — non-obvious shapes

(`GameCatalogDatasets.Served` is the source of truth for the list. Each is served at
`/api/v1/game-catalog/{key}` in a `GameCatalogDatasetEnvelope<T>`.)

- **characters**, **mows** and **npcs** are built from the datamine `gameconfig/units/lineup.json` (characters
  and MoWs: a unit with the `MachineOfWar` trait is a MoW) and `gameconfig/units/npc.json`, with
  `gameconfig/units/abilities.json` for damage profiles and MoW recipes (`UnitDatamineReader.cs`). Grouped
  internally as `units-{faction}` / `npcs-{faction}` (lowercased `FactionId`; faction-less loot objects →
  `npcs-objects`, `Objects`/`Neutral`), ordered by id. Weapons: `weapons[0]` melee, `weapons[1]` ranged
  (`Range`); absent ⇒ `""`/0 melee, null ranged. Traits drop the game's `Hero`. Damage lists = distinct
  `damageProfile`/`damageProfile_N` constants of the abilities, sorted; ability ids keep game order. Character
  `rankUpUpgrades` = `upgrades` rows ranked Stone1…; MoW primary/secondary = its two actives with the
  abilities' `upgrades` recipes, `mythicAbility` = `mythicAbilities[0]`. A rank-up row with the game's "Coming soon" placeholder upgrades (today every character's
  `Adamantine2` row, A2 → A3) is served as a prediction: each placeholder slot repeats the previous row's upgrade and the
  row carries `predicted: true`; the raw characters keep the placeholders (`Denormalization/PredictedRankUps.cs`). NPC stats map `FixedArmor`→`armour`,
  `StarLevel`→`stars` (absent ⇒ 0). No faction display names (the record's `Name` holds the faction id).
  An NPC serves `characterId`: the character with its game name in its faction (MoWs are not characters), with
  the exceptions curated in `Data/curated/npc-characters.json` by NPC id (a character id for a name that differs,
  `null` to unlink a false match). An entry that repeats the name match fails the load, so the list stays short
  (`Denormalization/NpcCharacterDenormalizer.cs`).
  Characters and MoWs also serve `summons` (`none` / `optional` / `conditional` / `forced`), curated in
  `Data/curated/unit-summons.json` (unlisted ⇒ `none`). The load fails when the curated units differ from the units
  with an ability that has a `summonHp…` variable, so a bump that adds a summoner needs its entry
  (`Denormalization/UnitSummonsDenormalizer.cs`).
  Characters and MoWs also serve `abilities`: the active then passive ability (a MoW's primary then secondary), each
  with `id`, `kind`, curated `roles` (`damage` / `support` / `utility`, one or more) and `target` (`none` / `single` /
  `aoe`) from `Data/curated/unit-abilities.json`, and `attack` (`melee` / `ranged`, else null) from the ability's
  `attackRangeType`. Every unit's every active and passive ability must be curated, so a bump that adds a unit or
  changes its abilities fails until they are (`Denormalization/UnitAbilitiesDenormalizer.cs`).
  Characters also serve `addedInVersion`, the game version (`major.minor`) whose files first held them, from
  `Data/curated/character-added-versions.json` (`null`, and omitted when served, for 1.43 and earlier). Clients compare
  it with the manifest's `gameVersion` to tell a new character. Every character must be listed, so a bump that adds
  one fails until its version is recorded (`Denormalization/CharacterAddedVersionsDenormalizer.cs`).
- **mows** is a plain array; the shared upgrade-cost ladder is its own dataset `mow-upgrade-costs`, keyed by the ability **level** it
  raises a MoW to (`level = rawIndex + 2`; level 1 is free). Levels past the game's ladder up to 65 are
  predicted (`predicted: true`, continuing the last step), and served MoW recipes are extended to level 65 by repeating
  their last row (`Denormalization/PredictedMowLevels.cs`); a Mythic MoW's Ability goal cap follows the ladder's top.
- **ascension-costs** is the shared `(rarity, stars)` orb/shard ladder — one shared progression, served as
  its own dataset, built from the datamine `gameconfig/units/heroProgressionSteps.json`. `stars` 0-14 map to
  `None` … `MythicWings` (progression `{rarity}:{label}`); `costs.shards`/`mythicShards`/
  `heroAscensionOrb{Rarity}` → `shards`/`mythicShards`/`orbs`+`orbRarity`. Row 0's game cost is the unlock, so
  `Common:None` is served free. Any other cost key fails startup, and validation requires exactly
  `ProgressionRules.ProgressionOrder`. **unlock-shard-costs** is the per-starting-rarity shard cost to unlock a
  character, built from the datamine `gameconfig/units/heroConversion.json` in rarity order (no Mythic: the game
  has none and no character starts there).
- **onslaught-rewards** is keyed by sector+tier id; each entry carries a `regular` reward-range list plus
  one `mythic` range (`{min, max}`, with a computed `midpoint`) and the tier's `badges`. Built from the datamine
  `gameconfig/battles/onslaught.json`: `regular` is the `shards_[heroId]` range of the `honorYourHeroesRewards`
  row for progression index 2, 5, 8, 11 and 14 (the top Common .. Legendary step before blue stars), `mythic`
  the `mythicShards_[heroId]` range for index 19, and `badges` the `tierWaves` round rewards summed per rarity
  (every wave of a round must give the same badge).
- **upgrades** carry a **nested recipe** tree: each craftable ingredient embeds its own `recipe`
  (recursively; cycle-guarded); base materials have `recipe: null`. No separate "expanded totals" table.
  Built from the datamine `gameconfig/upgrades.json`: `label`/`material` = the game's untranslated `name`
  (no `languages/*.json` in the catalog; localization is the apps' build step), `statType` `hp`/`dmg`/`fixedArmor` →
  `Health`/`Damage`/`Armour`, `crafting` → `craftable` + recipe. Grouped internally as
  `upgrades-{rarity}[-crafted]`, ordered by id. An empty name or unknown `statType` fails startup.
- **equipment** is built from the datamine `gameconfig/items.json` (keyed by item id; see **Datamine
  source**) and served as a plain array ordered by item type, then id. Each served level's `stats` is the
  game's stat block with five keys renamed to the names the dataset has always served (`critDmg`→`critDamage`,
  `critDmgBonus`→`critDamageBonus`, `blockDmg`→`blockDamage`, `blockDmgBonus`→`blockDamageBonus`,
  `fixedArmor`→`armor`); keys vary by equipment type. `upgradeLevels` is each level's own
  `goldCost`/`dustCost`/`mythicDustCost` (served as `goldCost`/`salvageCost`/`mythicSalvageCost`, absent ⇒ 0).
  In 1.43 every item of a rarity has the same ladder; `EquipmentDenormalizerTests` flags a bump that breaks
  that. Absent `abilityId` ⇒ `""`, `isRelic`/`isUniqueRelic` ⇒ false, `allowedUnits`/`allowedFactions` ⇒ `[]`.
- **character-ability-costs** is built from the datamine `gameconfig/units/abilityUpgradeCosts.json` (row N is the
  cost from ability level N to N + 1, served as `level: N + 1`). Each row is `gold` plus exactly one
  `abilityToken{Rarity}`; the key's suffix is the served `badges.rarity`. Any other row shape fails startup.
- **mow-upgrade-costs** is built from the datamine `gameconfig/units/abilityUpgradeCostsMoW.json` (row N, 0-based,
  serves `level: N + 2`): `dust` → `salvage` (absent ⇒ 0), `abilityToken{Rarity}` → `badges`,
  `itemAscensionResource_{Rarity}` → `forgeBadges` (absent ⇒ null), `machinesOfWarToken` → `components`. Any
  other key fails startup.
- **factions** and **damage-types** (game data the apps used to hardcode) are built from the
  datamine `gameconfig/units/factions.json` and `gameconfig/units/damageProfiles.json`
  (`Denormalization/FactionDenormalizer.cs`). A faction serves `alliance` (its single `traits` entry: Imperial, Chaos
  or Xenos), `unlockDateUtc` (`unlockTimestamp` as `yyyy-MM-ddTHH:mm:ssZ`) and `collectionFaction` (absent ⇒ false),
  ordered by unlock time, then id; that is not the apps' display order. A damage type serves the game's
  `piercingRatio` (a percentage, 0-100) and `traits` (absent ⇒ `[]`), ordered by id. Validation
  (`Validation/FactionValidation.cs`) fails the load when a character, MoW or non-object NPC has an unserved faction
  or a different alliance (`InvalidFaction`), or deals a damage type the dataset lacks (`InvalidDamageType`).
- **global-values** is a one-element list: the game-wide constants of the datamine
  `gameconfig/globalValues.json` the apps used to hardcode, under the game's names (`maxStamina`,
  `staminaRegenerationTime` in seconds, `wavesMaxStamina`/`wavesStaminaRegenerationTime` for Onslaught tokens,
  `campaignLevel*Stamina*` for limited-battle attempts, `minUnitsNeededForBattle`/`maxUnitsPossibleForBattle`,
  `terrifyingBonus`, `battleFatigueFleeChance(Overkill)`, `traitVariables` as shipped, sorted by key) plus
  `staminaShopTiers`: each `shop/staminaShopTiers.json` product resolved in `shop/products.json` to
  `{ productId, stamina, raidTickets, gems }`, in game order (`Denormalization/GlobalValuesDenormalizer.cs`). A
  missing or non-positive stamina or team value, a fatigue chance outside 0-100, or a tier that is not a gem-priced
  `stamina:N` (+ optional `raidTicket:N`) product fails the load. Add a field by binding it in `DatamineGlobalValues`
  (a new served field moves the derived `schemaHash`).
- **progression-rules** is a one-element list (`Denormalization/ProgressionRulesDenormalizer.cs`):
  `xpLevels` (the game's `units/xpLevels.json`; element i is the total XP to reach level i + 2), `xpBooks`
  (`consumables.json`, one per rarity in rarity order: `id`, `rarity`, `xpIncrease`, `gold`), `upgradeSlots`
  (`units/upgradeSlots.json` `xpLevelRequirements`, one row of six slot levels per rank from Stone1 to Adamantine2,
  served with its `rank`), and `heroProgressionSteps` / `mowProgressionSteps` (`units/heroProgressionSteps.json` /
  `heroProgressionStepsMoW.json`: `step`, `progression`, `rarity`, `stars`, the caps `maxXpLevel` + `maxRank` (the
  game's rank index as a `UnitRank` name; Mythic is Adamantine3) or `maxAbilityLevel`, the stat multipliers, and
  `hreShards` from `ascensionCosts` (null when absent)). Costs stay in `ascension-costs` and power multipliers in
  `unit-power`. A non-increasing XP curve, a missing book, a rank row count or width other than 20 × 6, or a ladder
  that doesn't walk `ProgressionRules.ProgressionOrder` fails the load.
- **hre** is one record per Hero Release Event of the datamine `liveEvents/heroReleaseEvent.json`,
  ordered by id (`Denormalization/HreDenormalizer.cs`): the `unlockableHero` (`heroId`, `baseRarity`, `maxRarity`),
  `featuredFaction` (`trackingFeaturedFaction`), `gameModes`, `scorePoints` (the game's multipliers and tables), the
  points `milestones` (`hreCurrency:N` each, not cumulative), the `missions` chain from `questId` along
  `successorQuests` in `quests/groups.json` (game task names, targets and parameters; the last is the `bonus`), the
  `leaderboard` (event N reads `heroReleaseLeaderboard` for N = 1, else `heroReleaseLeaderboard_N`: daily
  `hreCurrency` per 0-based starting position, and per phase the chest with its currency and minimum shards from
  `loot/chests.json`), the `chestShop` (every `hre_progress_chest_*` product of `shop/products.json` by chest id: cost
  and shard range) and the `ohSoCloseOffer` pricing. The per-step HRE ascension shards live in `progression-rules`.
  An unmappable reward, a broken quest chain or a missing leaderboard or chest fails the load;
  `Validation/HreValidation.cs` (`InvalidHre`) checks the hero, rarities, faction and mission task parameters.
- **incursions** is one record per MoW of the single Incursion event in the datamine `liveEvents/mowEvent.json`,
  ordered by `availableFromUtc`, then MoW id (`Denormalization/IncursionDenormalizer.cs`): the event-wide `tokens`
  (stamina), `minUnitsOfGrandAllianceNeeded` and `ohSoCloseOffer` repeated on each record, the `enhancements` its run
  maps use, and 14 `tiers` each with `battles` (board, `challenge` from its node's `battleType`, difficulty, Lightning
  Victory turns, `baseRewards`, `starRewards` [1★, 2★, 3★] as game reward strings, enemies grouped by npc and level)
  and `nodes` (the run-map DAG: `kind` battle/enhancement/chest, `unlockedBy`, `exclusiveWith`, chests inlined from
  `loot/chests.json`). A dangling node reference or malformed battle fails the load; `Validation/IncursionValidation.cs`
  (`InvalidIncursion`) checks the MoW, factions, rarities and enemy npcs. The game ships no Incursion schedule: the
  calendar's `incursion` definition and occurrences stay curated.
- **npc-encounters** inverts the battle data into one record per `(npcId, source, groupId)` with typed `battles`
  (`Denormalization/NpcEncounterDenormalizer.cs`, built last in the loader). Campaign / Campaign Event, Legendary
  Event, Quest Event, Incursion and Guild Raid encounters come from the finished served views (`campaign-battles` +
  `campaign-definitions` `releaseType`, `lre-battles`, `quest-events`, `incursions`, `raid-bosses`), so every `groupId`
  and `battleId` resolves in the dataset a client links to. Survival (`battles/battleSets.json` `survival_*` waves) and
  Onslaught (`battles/onslaught.json` `tierWaves` `enemies`) are read raw: `rounds` per season / tier; an Onslaught
  entry means the npc *can* appear (waves are a weighted pool). Guild raid units are their own unit sets: a boss /
  prime / field unit names its npc through `questUnitId`; a hero-based prime names a *character* and is skipped, any
  other non-npc id fails the load. Only `unit` / `machineOfWar` npcs are indexed (board power-ups are skipped); Sync
  PvP and tutorial-only sets are not read. No timing is served: the client joins `groupId` to `events-calendar`
  (`featuredCharacterId` for Legendary / Quest Events; any `incursion` window for Incursions). `Validation/NpcEncounterValidation.cs` (`InvalidNpcEncounter`) checks the
  ids resolve.
- **campaign-battles** is flat, keyed by globally-unique battle id, each carrying its `campaignGroupId`;
  **campaign-definitions** is keyed by `groupId` (metadata + `battleIds[]` only). Battle ids are also
  referenced from API test fixtures and the player-data transformer, so renaming a battle id is not a
  local change. Both are built from the datamine `battles/campaigns.json` (`Denormalization/CampaignDatamineReader.cs`).
  `Data/curated/campaign-curation.json` holds, per `GameCatalogDatasets.CampaignBattleGroups` key, only the
  datamine `campaign`s in order with V1's `battleIdPrefix`, plus `coreCharacters` for Indomitus (the tutorial
  names no units to unlock; curating them where the game has some fails). The rest follows the game: type is the
  campaign kind (an event campaign following another is `Extremis`), `groupId` the first campaign id
  (`eventStandardN` → `eventCampaignN`), `releaseType` `event` for event campaigns, core characters the
  `unlockedUnitIds` (or those of the campaign it follows), `faction` theirs, allies the `allowedFactions` in
  catalog faction order, `number` the campaign id's trailing n (`campaign1`/`mirror1`/`elite1`/`eliteMirror1` → 1,
  `eventStandard6` → 6; a storyline battle whose `campaignId` disagrees fails the load). Each battle serves its
  `energyCost` (`staminaCost`) and `lightningVictoryTurns` (`lightningVictory`; null when absent, as on Indomitus
  nodes 1–18). Battle ids are
  `{prefix}{battleId}` (`I07`), or `{prefix}C{node}B` for an event challenge battle (game `13B` → `AMSC13B`).
  Enemies are the indexed units of every team that is not `playerTeams` 1 (allies) — board power-ups have no
  index — counted per `npcId:index` and sorted by npc id, then index. Their `stars`/`rank` read the npc stat row
  at the 1-based index, for bosses and every other npc, and an index past the ladder fails the load. The
  `chanceId` is `{shard|mythicShard|upgrade<Rarity>}_{difficulty}` (`standard`, `mirror`, `elite` for both Elite
  kinds, `eventStandard`/`eventExtremis`, plus `Challenge`), resolved against the curated `drop-chances`.
- **LRE is split in two** (mirroring campaign-battles / campaign-definitions). Both are built from the datamine
  (`Denormalization/LreDatamineReader.cs`): `liveEvents/legendaryHeroEvent.json` names each event's lanes
  (lane 1 = alpha), quest groups, points ladder (`loot/tieredProgressRewards.json`) and chest shop
  (`shop/segments.json` → `shop/products.json` → `loot/chests.json`); battles, waves, the Acing score
  (`killPoints` / `defeatAll`) and restriction points and filters come from `battles/battleSets.json`, the
  progression shard costs from `units/heroProgressionStepsPerUnit.json`. The served event is the
  one unlocking the unit, its name the unit's; `battlesPoints` counts each battle's enemies; track names,
  `allowedUnitsFilter`, `enemies` and restriction names are generated by V1's rules (`buildTrackName`,
  `objectiveDisplayName`) from the disallowed factions, lane faction and objectives. Only `runStartDatesUtc` is
  curated, in `Data/curated/lre-curation.json` keyed by event unit. Each event also serves the game's `tokens`
  (stamina: `start`, `max`, `regenSeconds`, `regenAmount`, `dailyRefreshes`), `maxRuns` (`heroEventMaxRuns`) and
  `ohSoCloseOffer` pricing (shared record with `hre`); a missing or out-of-range value fails the load. **Its keys pick the served events**: add an
  event by adding its entry (every wave enemy id must already exist as an npc).
  - **`lres`** — the lightweight per-event list, keyed by the unit snowprint string (not a numeric id).
    Each track (alpha/beta/gamma) resolves `availableUnitIds` at runtime (apply `allowedUnitsFilter` to
    the character roster — so adding a character changes every track that doesn't exclude its
    alliance/faction) and references its battles by `battleIds`. Event timing is `eventStageStartDatesUtc`
    (`string[]` of `yyyy-MM-ddTHH:mm:ssZ`), served from the raw file's **`runStartDatesUtc`** (RFC 1123 or
    ISO 8601 UTC, normalised in order by `BuildEventStageStartDates`). **The index is the run number − 1**
    (element 0 starts run 1, element 2 run 3). Only announced runs are listed, as a **prefix with no gaps**
    (a later run cannot be listed before every earlier one); absent or `[]` serves `[]` ("no announced run").
    The client derives the current, ended and next run, and whether the event is finished (all 3 starts
    known and run 3's 7 days over), from the array (a run is a 7-day window); the server sends no run
    number, lifecycle or `finished` flag (the served catalog is hashed and must not depend on the clock).
    The curated file carries no `eventStage`, `nextEventDate`/`nextEventDateUtc` or `finished` either — all are
    derivable from `runStartDatesUtc`; don't re-add them when importing from V1. Enforced at load
    (`Validation/LreRunStartsValidation.cs`, `InvalidRunStartDates`): at most 3 entries, each parseable,
    strictly ascending, consecutive starts **at least 7 days apart** (closer would overlap). **To add the
    next run** when it is announced, append its start (`"Sun, 21 March 2027 00:00:00 GMT"`) to the event's
    `runStartDatesUtc` in `lre-curation.json`; it is a content-only change (only the `lres` hash moves).
    A track's `killPoints` is its **defeat-all base** (clients use it as the per-battle defeat-all points
    in per-unit points), not a kill score: it **must equal `defeatAll[0]`** (later `defeatAll` values may
    grow), and `defeatAll` must not be empty — enforced at load (`Validation/LreLanePointsValidation.cs`,
    `InvalidLaneKillPoints`). Example: V1's hand-kept Uthar file once carried `tauFarsight`'s 34 / 26 / 17
    (copied from the wrong file) instead of 30 / 34 / 43, skewing every Uthar leaderboard figure.
    **Missions** (`regularMissions` / `premiumMissions`) are generated from the event's `standard` and
    `premium` quest groups as V1's English lines (`LreTaskText` ports V1's `questsToMissionText`, labels from the
    reversed alias tables below, so a game task with no label fails the load) and are served as typed records
    `{ index, kind, count, faction, alliance, damageType, trait, text }` (raw order, `text` = the raw line,
    unused parameters `null`). `LreDenormalizer` matches each line against the ordered `LreMissionTemplates`
    (first match wins; the bare `"Defeat N <faction>"` fallback is last) and maps the captured label through an
    explicit alias table to the catalog id: factions → units/npcs `factionId` (`"AdMechs"` → `AdeptusMechanicus`,
    `"T'au"` → `Tau`, `"Death Guard"` → `DeathGuard`), alliances → `Imperial`/`Chaos`/`Xenos`, damage types →
    the units/npcs damage strings (`Bolter`, `Piercing`…), traits → `Data/curated/enums.json` trait ids (V1's labels:
    `"Big Target"` → `BigTarget`, `"Final Vengeance"` → `FinalJustice`, `"Deep Strike"` → `TeleportStrike`).
    `"Defeat N Daemon enemies"` (V1's `SlayEnemiesOfTrait`) is kind `defeatFaction` with `trait` `Daemon` and
    `faction` null. `Validation/LreMissionsValidation.cs` (`UnparsedMission`) fails the load on a line no
    template matches or a label with no alias, naming the event, file, list, index and line. **To add a mission
    template** (a new game quest task): add a `LreTaskText` case, then a `[GeneratedRegex]` with `count` (and at most one `label`) groups, a
    `LreMissionKinds` constant if the kind is new, and a `LreMissionTemplates` entry ahead of any broader
    pattern; then extend `LreMissionsTests` and land the apps companion (a new `kind` is a contract change for the
    client, which must map it; the derived `schemaHash` does not see string values). A new label for an existing kind is just an alias-table row (content-only). A refresh must not reorder or shrink a live
    event's mission lists: plans store ticks as positional indices, so a reorder moves ticks onto other
    missions (a shrink only drops the ticks past the end, on read).
  - **`lre-battles`** — the bulky per-battle records (`waves` trees), keyed `"{lreId}-{track}-{number}"`,
    tagged with `lreId` + `track`.
- **events** — `event-definitions` is served roughly as-is (structural rules); `events-calendar` is a
  date-indexed projection built at runtime from `event-definitions` + `event-occurrences` for the current UTC day,
  so its hash (and `sourceHash`) legitimately changes every day.
  A Home Screen Event definition scored by a datamine `liveEvents/homeScreenEvent.json` event gets that
  scoring merged into its served `config` as `config.hse` (variants → tiers/milestones/repeat, trackers, modifiers; see
  `EventsDenormalizer.BuildEventDefinitions`). An occurrence resolves its variant by `hseVariant`, else
  `targetFactionId`, else `default`; validation fails the load when one resolves to nothing.
- **event-shops** — one record per seasonal event shop (`Denormalization/EventShopsDenormalizer.cs`), with no
  hand-kept file. Events are **discovered** from `shop/merchants.json`: a `liveEventRequired` merchant named
  `<Month><Year>EventShop` (one shop for every week) or `<Month><Year>Week<N>EventShop` (one per week) belongs to event
  key `<Month><Year>`. Currency `seasonalEventCurrency<Month><Year>`, ladders `se_milestones_<month>_<year>` and
  `se_progress_chests_<month>_<year>[_week<N>]` (`loot/tieredProgressRewards.json`, chest ids resolved in
  `loot/chests.json`) and missions (`quests/groups.json` `seasonal_daily` / `seasonal_seasonal` /
  `seasonal_seasonal_premium`, prefix `<month>_<year>[_week<N>]`) follow the same naming. Events are **dated only by the
  calendar**: their weeks are the `ShopEvent` occurrences (`anniversary-event`, `armageddon-shop`) whose `eventKey`
  parameter is the event key, ordered by `weekNumber`; the optional `incomeFree` / `incomeBonusShipment` parameters
  become that week's `estimatedWeeklyIncome`. Slots reuse the `shops` variant projection. **Adding a new event** in a
  datamine bump: list the new `*EventShop` merchants, then author one `ShopEvent` occurrence per week in
  `event-occurrences.json` (7 days from 00:00 UTC, contiguous, `weekNumber` 1..W, `eventKey`, optional income; a shop
  week always runs the full 7 days even when the event's HSEs, theme window or quests end earlier, because its last
  day is for spending the remaining currency, so never end it with them); a new
  event name gets its own `ShopEvent` definition (and the apps an `events` locale name). A merchant with no calendar
  week is not served; a dated event whose week merchant, mission prefix or currency doesn't match fails the load
  (`Validation/EventShopsValidation.cs`). **When a datamine drops an old event's merchants**, the event simply stops
  being served (stored plans stay readable); `ShopEventCalendarTests` fails only for a week that has not ended yet
  whose `eventKey` has no merchant (a typo, or a calendar entry ahead of the datamine).

- **guild-war** is one record per live Guild War season of the datamine `globalconfig/guildWar.json` (keys
  `guildWarSeason[A-Z]`; `_staging`/`_fast`/`_ci2` test configs are dropped), ordered by id
  (`Denormalization/GuildWarDenormalizer.cs`). Seasons differ (Season D swaps the Landing Pads for `ComsStation` and
  `AntiAirBattery1/2`), so nothing is shared across records except `powerCaps` (`guildWarConfig.maxHeroPowerCap`,
  repeated). `zones` follow `defaultZoneTypeLayout` row by row with `zoneTypeConfigs` and `scorePerZoneType`; `tiers`
  are ordered by their first slot cap (Trooper..Hero); `levels` list each zone's tier; a buff's `abilities` are the
  `abilities` entry keyed by its `abilityId` (rarity null) or `{abilityId}_{Rarity}`, variables served uninterpreted.
  The game names no live season: wars store the one the player picks. A zone, tier, buff or level that doesn't hold
  together fails the load.
- **battle-boards** is one record per board a served battle names (`campaign-battles` `boardId`, `lre-battles` `mapId`,
  `quest-events`, `incursions` and `raid-bosses` `boardId`, `guild-war` maps), ordered by id, read from the datamine
  `boards/<boardId>.json` (`Denormalization/BattleBoardsDenormalizer.cs`, built after those views). It serves the grid,
  the visual-board placement, every tile and **every** spawn point set as `{ team, column, row }` (team 0 = player);
  each battle names its set by `spawnPointsSet` (raw `SpawnPointsSet`/`spawnPointsSet`, 0 when absent). Each board
  file is listed in `files.txt`: a bump that adds a battle on a new board fails the build naming the board and
  battle, so add its `boards/<id>.json` line and re-pull; `BattleBoardsDenormalizerTests` fails on a listed board no
  served battle uses. `guild-war` still embeds its own `board` per map.
- **survival-events** is one record per `liveEvents/seasonalEvent.json` entry with `includesSurvival`, id from the
  event name (`season_december_2026_event` → `december-2026`), ordered by id
  (`Denormalization/SurvivalEventsDenormalizer.cs`). Waves come from the `survival.battleSetId` battle set (one battle),
  enemies grouped by `npcId:N`; a summon power-up's `:N` is the summon NPC's stats row, not a count. Medals are read by
  name (`<medal>MedalWave`/`<medal>MedalReward`). Milestones and missions reuse the event shop readers (missions by the
  id's prefix, `crescendo_b_*`); chests are the `product_<prefix>_progress_chest_NN` products costing the event
  currency whose prefix contains every part of the id (`crescendo_event_a`). Offers are `initialOfferIds` through
  `shop/offers.json` and `shop/realMoneyProducts.json` (US price in cents). Dates come from calendar `survival`
  occurrences (`survivalEventId`); undated events serve nulls.
- **offers** is one record per `shop/realMoneyProducts.json` product, ordered by category then id
  (`Denormalization/OffersDenormalizer.cs`), each reward priced in Blackstone (`gems`) per unit. The price is the first
  rule of the curated `Data/curated/blackstone-prices.json` (one record, ordered regex `rules`, each `{ pattern, bs,
  basis, per, source }`, matched against the whole reward type) that matches, else the average contents of a
  `loot/chests.json` chest, else the expected value of a `loot/dropTables.json` table (weighted average; `dropAll` sums,
  `draft` takes the best pick), else `unknown`. `per: unlockShard` multiplies by the unlock shard cost of the unit the
  pattern's `unit` group names. `lhe_bundle_bonus` expands into the Quest Event's `offerBundleBonus` shards × 3 medals ×
  battles, `battlePassPremium` / `battlePassExtraPremium` into the summed `tieredProgressRewards` track of the
  `liveEvents/battlePass.json` entry with that number (`via` names the bonus). The event comes from the id:
  `_w<week>_<number>` (HRE Offers), `lhe_adventure_bundle_<number>`, `product_bp_<number>`. `valueBs` sums priced
  rewards at their midpoint. A bump that adds a reward type with no rule fails `OffersDenormalizerTests` naming the
  type: add a rule (a `projected` price, or `unpriced` when there is no fair one).

## Horde-mode tiers

`Data/curated/horde-mode-tiers.json` is a single hand-curated tier list (a one-element array) of how well a
character does in horde-style modes (many waves of weak enemies: Legendary Events today), served as
`horde-mode-tiers` with `characters` sorted by `unitId`. It is mode-agnostic on purpose; a consumer
decides how to use it. The apps' Legendary Event clear estimate multiplies combat power by each
character's multiplier and compares it with `lre-battles` `power` through a power ratio that lives in
the apps code (not in the catalog), so ratio changes ship as a web release.

- **`tiers`**: exactly `S`, `A`, `B`, `C`, `D` in that order, each `{ tier, multiplier }` with multiplier
  in (0, 5]. A character not listed is untiered ("not yet evaluated") and gets 1.0 (the baseline); the
  seeded tiers are all at or above it (S 1.90, A 1.70, B 1.45, C 1.20, D 1.00). D means "evaluated, weak
  in horde modes", so it shares the untiered 1.0 rather than penalising. Authoring ranges for a
  character's own multiplier (not validated): S 1.80–2.00, A 1.60–1.79, B 1.35–1.59, C 1.10–1.34,
  D 1.00–1.09.
- **`characters`** (`{ unitId, tier, multiplier? }`): `unitId` must be a character id (not a MoW or NPC),
  listed once; `tier` must be one of the tier names. Rank by summoning value, AoE / multi-hit and
  sustain. **`multiplier`** is an optional per-character override in (0, 5] that replaces the tier's
  value for that character; every seeded character sets one, to rank it within its tier. Put the
  evidence (estimate vs manual depth overrides) for a change in the PR description. It is omitted
  from the served JSON when not set.
- **`synergies`** (optional, on a character): up to 6 recommended teammates as character ids, best
  first, served in authoring order (the order ranks them, so it moves the hash); not the character
  itself, no duplicates; omitted when empty. Only ids: the strategy text (strengths, how to use, relic
  advice) is client locale content in the apps' `hordeStrategy` namespace.
- **`relics`** (optional, on a character): `{ equipmentId, multiplier }[]`, relic-conditional ratings.
  `equipmentId` must be a catalog relic (`isRelic`) whose `allowedUnits` includes the character, once
  per character; `multiplier` in (0, 5] and not below the character's base effective multiplier.
  Served sorted by `equipmentId`, omitted when empty. The client applies the highest one whose relic
  the synced roster has equipped (any level) in place of the base; the Tier List still ranks by base.
- Enforced at load (`Validation/HordeModeTiersValidation.cs`, `InvalidHordeModeTiers`). A value change
  only moves this dataset's hash; a new field moves the derived `schemaHash`.

## NPC tiers

`Data/curated/npc-tiers.json` is the enemy-side counterpart of `horde-mode-tiers`: a single hand-curated
tier list (a one-element array) of how much harder an NPC is in horde modes than its power says (summons,
anti-heal, pierce and plasma are under-rated by power), served as `npc-tiers` with `npcs` sorted by `npcId`.
The apps' Legendary Event clear estimate multiplies each battle enemy's power by its NPC multiplier before
comparing with the team's effective power.

- **`tiers`**: the same `S`, `A`, `B`, `C`, `D` names and (0, 5] range as `horde-mode-tiers`; D is 1.00
  (power is right). An NPC not listed is untiered and gets 1.0.
- **`npcs`** (`{ npcId, tier, multiplier? }`): `npcId` must be a catalog NPC id, listed once, and not a
  boss (an NPC with the `Hero` trait: Azrael, Gulgortz, ...); `multiplier` is an optional per-NPC override in
  (0, 5], omitted from the served JSON when not set. Seed: every regular NPC of the Legendary Events still in
  rotation (`lre-curation.json` lists a run date: Bile, Lysander, Farsight, Ûthar) at D, from their
  `legendaryHeroEvent.json` lanes' `battleSetId` (`battleSets.json` waves' `army`). When an event joins the
  rotation, add its regular NPCs; put the evidence (estimated vs real clear depths) for a coefficient in the
  PR description.
- **Current coefficients** (S 2.2, A 1.5, B 1.35, C 1.15, D 1.0) were fitted to Fabius Bile clear and fail
  results from PostHog (Nov 2026, about 2,300 battle attempts) together with the apps' clear curve: Hellblaster
  S; Warlock A; Wraithguard, Guardian and Deathwing Knight (`darkaNpc3Terminator`) B; Pink Horror and
  Nurglings C; everything else D. NPCs only ever get harder than their power (the fit's sub-1 values were
  floored at D with no loss of accuracy). The tier values are tied to the apps' curve constants, so refit
  both together.
- **Lysander refit** (Dec 2026, about 6,000 battles of run 2): Initiate D to B and Neophyte C to B (Black
  Templars on Beta were under-rated; the two always fight together, so Neophyte's own evidence is weaker), Ork
  Boy and Grot Tank C to D (Alpha was over-rated). Aggressor, Initiate with Pyreblaster and the Chaos NPCs on
  Gamma fit their tiers. The apps' curve kept its ratios; its Lysander Beta Psyker factor (0.65) was
  fitted with these tiers, so change them together.
- **Provisional tiers** (Nov 2026; Farsight and Uthar are not yet fitted, refit once clear data exists). For Lysander,
  Farsight and Uthar, tiers were judged from stats, abilities and traits, using the Bile fit as reference. Damage
  that ignores armour, and traits the game's power omits, push an NPC up. Abilities are already in power
  through `abilityPowerModifiers`. The tiers are: B for Aggressor, Chaos Terminator (`blackNpc2Terminator`),
  Skitarii Vanguard, Cadian Mortar Team, Sniper Drone and Stealth Battlesuit; C for
  Initiate with Pyreblaster, Havoc, Electro-priest, Tech-Priest Enginseer, Fire Warrior and Kroot
  (`tauNpc6Carnivore`). Uthar adds B for Ophydian Destroyer and Plague Marine, and C for Deathmark, Scarab Swarm
  and Poxwalker. Flayed One, Necron Warrior and Blightlord Terminator stay at D, because the maintainer
  judged from play that they are not a threat.

## Unit power

`unit-power` is the single record of the power tables the in-game power formula reads (the apps compute
character, MoW and NPC power from it plus `characters`/`mows`, `npcs`, `equipment` and `upgrades`). It is
bound from the datamine `gameconfig/units/` files: `heroProgressionSteps` / `heroProgressionStepsMoW` (20 steps
each; served as `heroProgressionSteps` / `mowProgressionSteps` with a `step` index), `damageProfileModifiers`,
`traitPowerModifiers`, `abilityPowerModifiers` (`{baseMultiplier}`, served as `modifier`), and
`abilityPowerCurve` (`active`/`passive` by ability level − 1, `relic` by relic level − 1), plus each
`lineup.json` unit's `powerMultiplier` (percent, absent ⇒ 100) and, for characters, `upgrades` plus
`upgradesStatIncrease` (one row per rank, each value the increase of the upgrade id at the same position).

## Datamine source

`TacticusPlanner/tacticus-planner-data-mines` (private) extracts the game's config from every PC build into
`raw/` and tags each merged datamine `v<version>`. The workspace `tp-bump-datamine` skill
(`tacticus-planner-dev`) runs a release and bumps this repo and the apps to it together.

- **`Data/datamine/REF`** — one line, `<tag> <40-hex sha>` (e.g. `v1.43.157.2989 e5c8…`). The SHA wins: a forced
  datamine re-run moves the tag. `local <path>` marks a copy from a working tree; tests reject it.
- **`Data/datamine/files.txt`** — the allowlist of `raw/`-relative paths (sorted, `#` comments). List a file
  only in the change whose denormalizer reads it. Copies are public (this repo is public); that was accepted.
- **Refresh** — `dotnet run scripts/pull-datamine.cs -- v<version>` (uses your git credentials), or
  `-- --source ../tacticus-planner-data-mines` while developing. It copies byte for byte, prunes unlisted
  copies, and rewrites `files.sha256` and `REF`. Never edit `Data/datamine/raw/**` by hand.
- **Gate** — `DatamineSourceTests` fails on a `local` or malformed pin, a missing or unlisted copy, and any
  checksum mismatch.
- **Migrating a dataset** — bind its denormalizer to `DatamineFiles.Open(...)`, delete the hand-kept raw file,
  and either keep the served shape (the manifest snapshot shows only real game-data hash moves, each explained
  in the PR) or rename to the game's terms (the apps companion; `schemaHash` moves by itself), never both in one
  change. Renamed ids that user data stores (battle ids, LRE ids, mission indices) need a data migration.
  Migrated: `equipment`, `character-ability-costs`, `mow-upgrade-costs`, `ascension-costs`, `unlock-shard-costs`,
  `upgrades`, `characters`, `mows`, `npcs`, `unit-power`, `raid-bosses` (`globalconfig/guildBoss/`; the
  game's unit sets are merged and must agree), `shops` (four merchants of `merchants.json`), `mythic-quests`
  (`mythic_{characterId}_{number}` quests of the `hero` group in `quests/groups.json`), `onslaught-rewards`,
  HSE scoring, `quest-events` (`liveEvents/linearHeroEvent.json`; no battle `power`,
  which the game config does not hold; each event serves its `tokens` bank (`max`, `regenSeconds`, `regenAmount`,
  `refillGemsCost`) and `scorePoints` (`pointsPerStar`, `maxPointsForLightningVictory`)). `quest-crates` stays hand-kept: the game gives each Quest Event its own
  crate track, so serving it needs a shape change. `lres` and `lre-battles` (see **LRE** above),
  `campaign-battles` and `campaign-definitions` (see **campaign-battles** above). Step 6 is done. A migrated dataset is refreshed by bumping `REF`, not by the V1 steps below.

## Updating to a new in-game version

**For datasets not yet migrated to the datamine there is no re-runnable pipeline.** The original raw data came
from one-off Python transforms that were removed; their `Data/**` files are the committed source of truth,
refreshed by hand against the V1 datamine. Bump `REF` (above) in the same refresh.

**Source of truth for what changed:** the V1 frontend repo (`tacticusplanner`), `develop` branch,
`src/fsd/4-entities/*/data/*.json`. Find the datamine commits (messages like `"1.41 from the apk"`,
`"Sync game data for the new patch"`) to scope the diff, but reconcile against the *endpoint state* of the
target version, not the commit diffs (those are noisy with reformatting).

**Method: reconcile per dataset, don't wholesale-replace.** For each catalog dataset, diff the V1 source
at the target version against the current catalog: compare the **id set** (adds / removes / renames) and
then **field-by-field** for common ids. Apply the real content changes; ignore representation churn.
V1's datamine has regressed fidelity in places (post-1.41 it stopped populating npc ability-damage-type
arrays and dropped zero-valued fields) — porting such a file verbatim is a *downgrade*; take only the
genuine game changes.

**V1 → catalog field mapping (the non-obvious parts):**

- **characters**, **mows**: now from the datamine (see **characters**, **mows** and **npcs** above); refresh by bumping `REF`.
- **mythic-quests**: now from the datamine (see above); refresh by bumping `REF`. Rewards stay the game's
  `"type[:amount]"` strings, parsed with a closed pattern set — a new reward kind fails startup until
  `MythicQuestRewardParser` learns it. Task text templates are **not** catalog data: they go to the apps
  `mythicQuestTasks` namespace (`apps/web/public/locales/en/`).
- **npcs**: now from the datamine (see above); refresh by bumping `REF`.
- **upgrades**: now from the datamine (see **upgrades** above); refresh by bumping `REF`.
- **unit-power**, **raid-bosses**, **shops**: now from the datamine (see above); refresh by bumping `REF`.
- **event-shops**: from the datamine, dated by the calendar; a bump that ships a new event needs its `ShopEvent`
  calendar weeks (see **event-shops** above).
- **campaign-battles**: now from the datamine (see **campaign-battles** above); refresh by bumping `REF`. A new
  campaign or event needs a `campaign-curation.json` entry and a `CampaignBattleGroups` key (startup fails when
  the two disagree).
- **LRE**: now from the datamine (see **LRE** above); refresh by bumping `REF`. Only run dates
  (`lre-curation.json`) are maintained by hand: take confirmed run dates from the maintainers.
- **client-side companion** (`tacticus-planner-apps`): new characters/equipment/traits need assets under
  `apps/web/public/game_catalog/` (portraits `characters/ui_image_RoundPortrait_{slug}_01.png` + full
  `ui_image_portrait_*`, equipment `equipment/ui_icon_item_{id}.png`, traits
  `traits/ui_icon_trait_{slug}_01.png`, relic abilities `abilities/ui_icon_ability2_{abilityId}.png`), an
  entry in `packages/game-catalog/src/game-entities/character-icon-overrides.ts` when the id→slug
  derivation diverges from the asset filename, and display names in
  `apps/web/public/locales/en/characters.json`. Source assets from
  `tacticusplanner/src/assets/images/snowprint_assets/`. **Asset filenames must match the catalog id
  exactly, including letter case** — V1's files sometimes differ in case (`DaemonFleshPlate` vs the id
  `DaemonfleshPlate`), which works on Windows and breaks on the case-sensitive host; rename on copy.
- **client-side game text** (`tacticus-planner-apps`): ability rules text (`npcAbilityText`, all four
  locales) is generated from the catalog's ability ids plus V1's ability table and localized descriptions.
  After any refresh that touches characters, npcs, mows or relic equipment, run
  `node apps/web/scripts/generate-ability-text-i18n.mjs` in the apps repo (it reads this repo's `Data/**`
  and V1 from the sibling checkouts); it fails when the uncovered-id set or a relic ability icon drifts
  from its known gaps. Commit the regenerated locale files with the refresh.

- **HSE scoring**: now from the datamine `liveEvents/homeScreenEvent.json` (ladders from
  `loot/tieredProgressRewards.json`, stat boosts from `units/abilities.json`); refresh by bumping `REF`.
  `EventDatamineReader.HseSources` maps each game event name (without `_tier_high`/`_mid`/`_low`) to a
  definition id, variant key and scope; add a row for a new event (and the definition in `event-definitions.json`
  first), and give a new occurrence an `hseVariant` parameter when its ladder isn't the definition's `default`. A
  tier whose ladder the game no longer has is skipped. `raidBattles` (campaign sweep) trackers are dropped; each
  one's modes are covered by a `killUnits` tracker with equal points. The reader fails on shapes it can't represent
  (empty allow lists, per-tier tracker differences, unknown tracker or modifier types).

**Finish:** nothing to bump (`version`, `gameVersion` and `schemaHash` are all derived).
Then run the checklist below and promote the manifest snapshot.

## Editing checklist

1. Edit the raw `Data/**` json (or add a new `{key}.json` + register its key in `GameCatalogDatasets`).
   Keep files LF, 2-space indent, trailing newline (`json.dumps(d, indent=2, ensure_ascii=False) + "\n"`
   round-trips; force `newline="\n"` when scripting on Windows).
2. If a **served shape** changes: update the relevant `Models/*` view record + the
   `Denormalization/*Denormalizer` builder + any `Validation/*` cross-ref (the derived `schemaHash` follows;
   nothing to bump).
3. `dotnet build TacticusPlanner.slnx` (the catalog compile fails the build on bad data), then
   `dotnet test tests/TacticusPlanner.GameCatalog.Tests/...` and
   `dotnet test tests/TacticusPlanner.Api.Tests/...`.
4. The manifest snapshot is an **API-level** Verify test
   (`tests/TacticusPlanner.Api.Tests/GameCatalogSnapshotTests`) that hits the live manifest endpoint;
   `sourceHash` and the `events-calendar` hash are scrubbed as `{time-dependent}`. On a mismatch, review
   the `*.received.txt` diff (expect: `gameVersion`/`version` plus exactly the dataset hashes you touched),
   then promote it to `*.verified.txt`. Run with `DiffEngine_Disabled=true` to suppress the diff-tool popup.
5. `dotnet format TacticusPlanner.slnx --verify-no-changes`.
