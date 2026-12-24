## MODIFIED Requirements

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
