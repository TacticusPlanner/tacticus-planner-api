## Purpose

Defines the supported unit-centered goal target model.

## Requirements

### Requirement: Goals target Characters or Machines of War

The goal API SHALL accept Character and Mow entity types and SHALL reject unsupported entity discriminators. It SHALL not expose Item as a goal entity type.

#### Scenario: Item goal request is rejected

- **WHEN** a caller submits entity type Item
- **THEN** validation rejects the request as unsupported

### Requirement: UpgradeItem goal type is removed

The goal API and generated OpenAPI SHALL not expose UpgradeItem or its equipment-level config. Ordinary Character/MoW Upgrade goals SHALL remain supported.

#### Scenario: UpgradeItem request is rejected

- **WHEN** a caller submits goal type UpgradeItem
- **THEN** validation rejects the request as unsupported

#### Scenario: Unit Upgrade remains supported

- **WHEN** a valid Character/MoW Upgrade request contains valid upgrade-material targets
- **THEN** creation succeeds

### Requirement: Material target terminology is unambiguous

Domain/API symbols for ordinary Upgrade goal targets SHALL use UpgradeMaterial terminology while preserving the wire element fields `upgradeId` and `quantity`.

#### Scenario: OpenAPI describes material targets

- **WHEN** OpenAPI is generated
- **THEN** ordinary Upgrade request/response schemas use material-target names and contain `upgradeId` and `quantity`

### Requirement: Goal farming config carries an acquisition-source set

`GoalConfig` SHALL expose `acquisitionSources`: an ordered list of entries, each with a
`kind` string and an `ids` string list. `kind` SHALL be validated against a server-owned
allow-list — `Campaign`, `Onslaught`, `Shop` — that MAY be extended with further values
without a wire-contract break. A request whose `acquisitionSources` contains an entry with a
`kind` outside the allow-list SHALL be rejected.

#### Scenario: Allow-listed kinds are accepted

- **WHEN** a Character Ascension goal is created with `acquisitionSources` of
  `[{ kind: "Campaign", ids: [<valid battle id>] }, { kind: "Onslaught", ids: [] }]`
- **THEN** creation succeeds and the goal round-trips with those two entries in order

#### Scenario: Unknown kind is rejected

- **WHEN** a goal request contains an `acquisitionSources` entry with `kind` `"Auction"`
- **THEN** validation rejects the request as unsupported

### Requirement: Acquisition-source ids are validated per kind

For a `Campaign` entry, every id SHALL be a shard-farm battle id available to the target
character (the same regular/mythic battle-id sets already used to validate shard farming);
an unknown or wrong-type battle id SHALL be rejected. For a `Shop` entry, every id SHALL
match the `<shopId>:<rewardType>` shape and reference a shop the server knows, where
`<rewardType>` is either a character-shard reward (`shards_<unitId>` /
`mythicShards_<unitId>`) or one of the four Mythic upgrade-material reward ids `upgHpM001`,
`upgHpM002`, `upgHpM003`, `upgHpM004`. Any other reward type SHALL be rejected. A `Shop` entry
MAY carry an empty `ids` list. An `Onslaught` entry SHALL carry an empty `ids` list; a
non-empty one SHALL be rejected.

#### Scenario: Invalid campaign battle id is rejected

- **WHEN** a `Campaign` entry lists a battle id that is not one of the target character's
  shard-farm battles
- **THEN** validation rejects the request

#### Scenario: Malformed shop offer id is rejected

- **WHEN** a `Shop` entry lists an id that does not match `<shopId>:<rewardType>` or names an
  unknown shop
- **THEN** validation rejects the request

#### Scenario: Mythic material shop offer id is well-formed

- **WHEN** a `Shop` entry lists `guild:upgHpM004`
- **THEN** the id passes the shape check

#### Scenario: Other upgrade-material reward type is rejected

- **WHEN** a `Shop` entry lists `guild:upgDmgL202` (a Legendary material, not one of the four
  Mythic materials)
- **THEN** validation rejects the request

#### Scenario: Onslaught entry with ids is rejected

- **WHEN** an `Onslaught` entry has a non-empty `ids` list
- **THEN** validation rejects the request

### Requirement: Source kinds are gated by entity and goal type

`Onslaught` entries SHALL be accepted only for Ascension goals, for Characters and Machines of
War. `Campaign` and `Shop` entries SHALL be accepted for Unlock and Ascension goals, for
Characters and Machines of War, and their `Shop` ids SHALL be unit-shard rewards only. `Shop`
entries SHALL also be accepted for Character Rank goals, Character and Machine-of-War Upgrade
goals, and Machine-of-War Ability goals, and their `Shop` ids SHALL be Mythic upgrade-material
rewards only. `Campaign` and `Onslaught` entries SHALL be rejected for Rank, Upgrade, and Ability
goals (their campaign upgrade-node override remains `farmingLocationIds`). Any acquisition-source
entry SHALL be rejected for Character Ability goals. These rules SHALL apply identically on goal creation,
combined goal creation, and goal update.

#### Scenario: Onslaught on a Machine-of-War Ascension goal is accepted

- **WHEN** a Machine-of-War Ascension goal request includes an `{ kind: "Onslaught", ids: [] }` entry
- **THEN** creation succeeds

#### Scenario: Onslaught on an Unlock goal is rejected

- **WHEN** a Character Unlock goal request includes an `{ kind: "Onslaught" }` entry
- **THEN** validation rejects the request

#### Scenario: Shop source on a Character Unlock goal is accepted

- **WHEN** a Character Unlock goal request includes a valid `{ kind: "Shop", ids: [...] }`
  entry
- **THEN** creation succeeds and the entry round-trips

#### Scenario: Mythic material shop source on a Character Rank goal is accepted

- **WHEN** a Character Rank goal is created with `acquisitionSources` of
  `[{ kind: "Shop", ids: ["guild:upgHpM004", "crusade:upgHpM004"] }]`
- **THEN** creation succeeds and the goal round-trips with that entry, alongside any
  `farmingLocationIds` it was created with

#### Scenario: Mythic material shop source on a Character Upgrade goal is accepted

- **WHEN** a Character Upgrade goal targeting `upgHpM004` is updated with
  `acquisitionSources` of `[{ kind: "Shop", ids: ["rogue-trader:upgHpM004"] }]`
- **THEN** the update succeeds and the entry round-trips

#### Scenario: Explicit empty shop selection round-trips

- **WHEN** a Character Rank goal is saved with `acquisitionSources` of
  `[{ kind: "Shop", ids: [] }]`
- **THEN** the goal round-trips with exactly that entry, distinct from a goal whose
  `acquisitionSources` is `null`

#### Scenario: Shard offer on a Rank goal is rejected

- **WHEN** a Character Rank goal request includes `{ kind: "Shop", ids: ["guild:shards_ragnar"] }`
- **THEN** validation rejects the request

#### Scenario: Mythic material offer on an Ascension goal is rejected

- **WHEN** a Character Ascension goal request includes `{ kind: "Shop", ids: ["guild:upgHpM004"] }`
- **THEN** validation rejects the request

#### Scenario: Campaign entry on a Rank goal is rejected

- **WHEN** a Character Rank goal request includes `{ kind: "Campaign", ids: [] }`
- **THEN** validation rejects the request

#### Scenario: Mythic material shop source on a Machine-of-War Ability goal is accepted

- **WHEN** a Machine-of-War Ability goal for `ultraDreadnought` is created with
  `[{ kind: "Shop", ids: ["guild:upgHpM004"] }]`
- **THEN** creation succeeds and the entry round-trips

#### Scenario: Shop entry on a Character Ability goal is rejected

- **WHEN** a Character Ability goal request includes a `{ kind: "Shop" }` entry
- **THEN** validation rejects the request

#### Scenario: Shard shop source on a Machine-of-War goal is accepted

- **WHEN** a Machine-of-War Unlock or Ascension goal for `astraOrdnanceBattery` is created with
  `[{ kind: "Campaign", ids: [] }, { kind: "Shop", ids: ["rogue-trader:shards_astraOrdnanceBattery"] }]`
- **THEN** creation succeeds and the entries round-trip

#### Scenario: Mythic material offer on a Machine-of-War Ascension goal is rejected

- **WHEN** a Machine-of-War Ascension goal request includes `{ kind: "Shop", ids: ["guild:upgHpM004"] }`
- **THEN** validation rejects the request

### Requirement: FarmingLocationIds retains its upgrade-node role

`GoalConfig.farmingLocationIds` SHALL be accepted and returned as the Rank/Ability upgrade-node farming override. Unlock and Ascension shard sources SHALL be expressed only through `acquisitionSources`.

On goal creation and on the details edit, a non-empty `farmingLocationIds` SHALL be validated against the Game Catalog by goal type:

- On Rank, Ability and Upgrade goals, every id SHALL be a campaign battle id.
- On an Unlock goal, every id SHALL be one of the character's regular shard battles.
- An Ascension goal SHALL take none.

A goal SHALL carry at most 100 ids. A violation SHALL be a 400 that changes nothing.

#### Scenario: Rank goal farming override round-trips

- **WHEN** a Rank goal is created with `farmingLocationIds` set
- **THEN** the goal round-trips with the same `farmingLocationIds` and no `acquisitionSources`
  is required

#### Scenario: Unknown campaign battle

- **WHEN** a Rank goal is created with a `farmingLocationIds` entry that is not a catalog campaign battle
- **THEN** the response is 400 and no goal is created

#### Scenario: Farming locations on an Ascension goal

- **WHEN** an Ascension goal is created or edited with a non-empty `farmingLocationIds`
- **THEN** the response is 400 directing the caller to acquisition sources

#### Scenario: Too many farming locations

- **WHEN** a goal is created or edited with 101 `farmingLocationIds`
- **THEN** the response is 400 `validation`

### Requirement: Acquisition sources can be edited on an existing goal

`UpdateGoalRequest` SHALL allow replacing a goal's `acquisitionSources`,
subject to the same per-kind and entity/goal-type validation as creation. Clearing the field
SHALL reset the goal to unrestricted campaign farming.

#### Scenario: Adding a shop source to an existing goal

- **WHEN** an existing Character Ascension goal is updated with `acquisitionSources` that adds
  a valid `Shop` entry
- **THEN** the update succeeds and a subsequent read returns the shop entry

#### Scenario: Invalid update is rejected without changing the goal

- **WHEN** an update sends an `acquisitionSources` entry with an unknown `kind`
- **THEN** the update is rejected and the goal's stored sources are unchanged

### Requirement: Upgrade goal targets accept decomposed base materials

An Upgrade goal target SHALL be accepted when its upgrade id is relevant to the selected
unit, where relevance is the union of:

- the upgrade ids named directly by the unit's own progression — a Character's rank-up
  ladder, or a Machine of War's primary and secondary ability recipes; and
- the base upgrade ids obtained by expanding every crafted upgrade in that set through its
  recipe, recursively, until only non-craftable upgrades remain. Expansion SHALL track
  visited upgrade ids and SHALL NOT revisit one already expanded, so a recipe cycle
  terminates instead of recursing indefinitely.

Targets outside that union SHALL be rejected.

#### Scenario: A crafted upgrade's base ingredient is accepted

- **GIVEN** a Character whose rank-up ladder names a crafted upgrade, and a base upgrade
  that appears only inside that crafted upgrade's recipe and nowhere on the ladder itself
- **WHEN** a caller creates an Upgrade goal targeting that base upgrade
- **THEN** the request is accepted

#### Scenario: A nested ingredient is accepted

- **GIVEN** a crafted upgrade on the unit's progression whose recipe contains another
  crafted upgrade
- **WHEN** a caller targets a base upgrade reachable only through that nested recipe
- **THEN** the request is accepted

#### Scenario: A literal ladder upgrade remains accepted

- **WHEN** a caller targets a crafted upgrade named directly by the unit's own progression
- **THEN** the request is accepted

#### Scenario: An unrelated upgrade is still rejected

- **WHEN** a caller targets an upgrade that is neither named by the unit's progression nor
  reachable by expanding that progression's crafted recipes
- **THEN** validation rejects the request as not relevant to the selected unit

### Requirement: Progression-derived target caps resolve against the request's effective progression

A target bound that is derived from a unit's progression SHALL be evaluated
against that unit's **effective progression** for the request, not against its
live progression alone. The effective progression SHALL be the higher, on the
progression ladder, of:

- the unit's live progression as recorded in the account's player data, and
- the highest Ascension target present in the same creation request among the
  specs in the goal being validated's full transitive dependency closure (its
  direct dependencies, and their dependencies, and so on) — not only specs it
  directly depends on, and
- the end of every existing Ascension goal reachable from the `dependsOnGoalIds` of
  that closure (see `goal-dependencies`).

For a goal that depends on no Ascension spec in the request and on no existing
Ascension goal, the effective progression SHALL equal the live progression.

A unit with no player data recorded SHALL be treated as having no live
progression contribution; the effective progression is then determined solely
by the depended-upon Ascension targets above.

#### Scenario: Ability target above the live cap is accepted with a depended-upon Ascension

- **GIVEN** a Character whose live progression caps ability levels below the requested level
- **WHEN** one combined request contains an Ascension goal whose target raises the cap to at
  or above the requested level, and an Ability goal declaring a dependency on that Ascension
  spec
- **THEN** the request is accepted and both goals are created

#### Scenario: Ability target above the live cap is rejected without an Ascension

- **GIVEN** a Character whose live progression caps ability levels below the requested level
- **WHEN** a request contains only that Ability goal
- **THEN** the request is rejected, identifying the cap that the target exceeds

#### Scenario: Ability target above even the ascended cap is rejected

- **GIVEN** a Character whose live progression caps ability levels below the requested level
- **WHEN** one combined request contains an Ascension goal whose target still caps ability
  levels below the requested level, and an Ability goal depending on it
- **THEN** the request is rejected, identifying the cap that the target exceeds

#### Scenario: Single-goal creation is unaffected

- **WHEN** an Ability goal is created on its own with a target at or below the cap implied by
  the unit's live progression
- **THEN** creation succeeds

### Requirement: The raised cap requires a declared dependency

A goal SHALL obtain a progression-derived cap above its live one only from
Ascension specs it declares a dependency on within the same request, or from
existing Ascension goals reachable from the `dependsOnGoalIds` of its
in-request dependency closure (see `goal-dependencies`). An
Ascension spec present in the request but not depended upon SHALL NOT raise
another spec's cap.

#### Scenario: Undeclared Ascension does not raise the cap

- **GIVEN** a Character whose live progression caps ability levels below the requested level
- **WHEN** one combined request contains a qualifying Ascension goal and an Ability goal that
  declares no dependency on it
- **THEN** the request is rejected, identifying the cap that the target exceeds

#### Scenario: Dependency on a non-Ascension spec does not raise the cap

- **GIVEN** a Character whose live progression caps ability levels below the requested level
- **WHEN** an Ability goal declares a dependency only on an Unlock spec in the same request
- **THEN** the request is rejected, identifying the cap that the target exceeds

### Requirement: Unlock eligibility counts shop shard offers

A Character SHALL be eligible for an Unlock goal when the Game Catalog gives it at least one
campaign shard-farm node OR at least one regular shard offer in any catalog shop (a shop variant
whose `unitId` is the character and whose reward type is `shards_<unitId>`). A mythic-only shop
offer (`mythicShards_<unitId>`) SHALL NOT make a character eligible, since unlocking consumes
regular shards. A character that is already owned SHALL still be rejected. A character with
neither source SHALL be rejected.

#### Scenario: Shop-only character is accepted

- **GIVEN** a catalog character with no campaign shard nodes and a `shards_<id>` variant in a shop, not owned by the player
- **WHEN** a Character Unlock goal is created for it
- **THEN** the request is accepted

#### Scenario: Mythic-only shop offer is rejected

- **GIVEN** a catalog character with no campaign shard nodes whose only shop variant is `mythicShards_<id>`
- **WHEN** a Character Unlock goal is created for it
- **THEN** the request is rejected as unavailable

#### Scenario: No source is rejected

- **GIVEN** a catalog character with neither campaign shard nodes nor shop shard variants
- **WHEN** a Character Unlock goal is created for it
- **THEN** the request is rejected as unavailable

#### Scenario: Owned shop-only character is rejected

- **GIVEN** a shop-only catalog character the player already owns
- **WHEN** a Character Unlock goal is created for it
- **THEN** the request is rejected as already unlocked

### Requirement: Upgrade goals carry an optional progression range

An Upgrade goal's config SHALL accept, in addition to `targets`, up to three optional range groups:
`rankRange { start, end }`, `activeRange { start, end }` and `passiveRange { start, end }`. Each
group is either fully present or absent. A Character Upgrade goal SHALL accept only `rankRange`; a
Machine of War Upgrade goal SHALL accept only `activeRange` and `passiveRange`, each independently
optional. A group that does not belong to the owning entity type SHALL be rejected. A goal with no
range group remains valid and SHALL be returned with all three groups null. Ranges SHALL NOT affect
which upgrade ids are relevant to the unit (see "Upgrade goal targets accept decomposed base
materials").

#### Scenario: Character Upgrade goal with a rank range

- **WHEN** a caller creates an Upgrade goal for the Character `ultraApothecary` with
  `rankRange { start: Stone2, end: Stone4 }` and a target of `upgArmC002` × 5
- **THEN** the goal is created and its detail returns the same `rankRange`

#### Scenario: MoW Upgrade goal with one ability track

- **WHEN** a caller creates an Upgrade goal for the MoW `astraOrdnanceBattery` with
  `activeRange { start: 1, end: 5 }` and no `passiveRange`
- **THEN** the goal is created, `activeRange` is returned and `passiveRange` is null

#### Scenario: Range group of the wrong unit kind is rejected

- **WHEN** a caller submits `rankRange` for a Machine of War, or `activeRange` for a Character
- **THEN** validation rejects the request

#### Scenario: Invalid range bounds are rejected

- **WHEN** a range has `end <= start`, a rank outside the rank ladder, or an ability level beyond
  the track's ladder
- **THEN** validation rejects the request with a message naming the offending range

#### Scenario: Range-less goal

- **GIVEN** an Upgrade goal created without any range group
- **WHEN** its detail is read
- **THEN** all three range groups are null and the goal remains editable

### Requirement: Upgrade goals can link to the goals they pre-farm for

An Upgrade goal SHALL carry `linkedGoalIds`, the same unit's goals it pre-farms for, in link order: Rank
goals for a Character, Ability goals for a Machine of War. Creation (`linkedGoalIds` on a goal spec) and
the edit endpoint (`linkedGoalIds`, a complete replacement; empty unlinks) SHALL accept only distinct ids, at
most 10, each naming an Active or Paused goal of that kind on the same unit; anything else, or links on a
goal that is not an Upgrade goal, SHALL be rejected with a 400 and nothing saved. Every goal's detail SHALL
carry the list (empty when unlinked). Deleting a goal, alone or with its project, SHALL remove it from every
Upgrade goal's links. A linked goal that is completed or archived SHALL stay in the list; clients consider
only in-flight links. Clients count a linked Upgrade goal's pieces toward the linked goals' slots; an
unlinked one keeps the implicit link of an overlapping range on the same unit.

#### Scenario: Link on create, unlink and relink on edit

- **GIVEN** a character's Rank goal
- **WHEN** an Upgrade goal for that character is created with `linkedGoalIds` naming it, then edited with
  an empty list, then edited with it again
- **THEN** the detail carries the Rank goal's id, then none, then the id again

#### Scenario: Link to another unit's goal

- **GIVEN** a Rank goal for another character
- **WHEN** an Upgrade goal is created linking to it
- **THEN** the request is rejected with a 400 and no goal is created

#### Scenario: Deleting a linked goal

- **GIVEN** an Upgrade goal linked to a Rank goal
- **WHEN** the Rank goal is deleted
- **THEN** the Upgrade goal's `linkedGoalIds` is empty

### Requirement: Goal types accept the entity types they apply to

Rank goals SHALL be accepted only for Characters. Unlock, Ascension, Ability and Upgrade goals SHALL be accepted for Characters and Machines of War. An Unlock goal SHALL be rejected when the account already owns the unit. A Character Unlock goal SHALL additionally require a campaign shard node or a regular shard shop offer in the catalog; a Machine-of-War Unlock goal SHALL NOT require one.

#### Scenario: Unowned Machine of War gets an Unlock goal

- **GIVEN** the account does not own the Astra Ordnance Battery
- **WHEN** a combined request creates an Unlock goal and an Ability goal depending on it for that Machine of War
- **THEN** both goals are created and the Ability goal depends on the Unlock goal

#### Scenario: Rank goal for a Machine of War is rejected

- **WHEN** a request creates a Rank goal for a Machine of War
- **THEN** validation rejects the request

### Requirement: A Mythic Machine of War's ability cap follows the served cost ladder

The Ability cap of a Machine of War at Mythic SHALL be the higher of the game's Mythic cap and the top level of the served `mow-upgrade-costs` ladder, including predicted rungs. Characters and lower rarities SHALL keep the game's caps.

#### Scenario: A predicted level

- **WHEN** a Machine of War with no synced progression gets an Ability goal to level 65
- **THEN** the goal is accepted, and a goal to level 66 is rejected

### Requirement: A goal can leave its levels to the player

A goal's config SHALL carry `manualXp`, false by default: the player levels the character without XP books, so the goal claims none and gets no XP date. It SHALL be accepted only on Character Rank and Character Ability goals. Creation sets it, and an edit replaces it only when the request sends it.

#### Scenario: Edit without the field

- **GIVEN** a Rank goal with `manualXp` true
- **WHEN** its notes are edited without sending `manualXp`
- **THEN** it stays true

#### Scenario: Goal that needs no levels

- **WHEN** an edit sets `manualXp` true on an Ascension goal
- **THEN** it is rejected with 400 for `details.manualXp` and nothing is saved
