## Why

Game update 1.45 reworked Hero Release Events. An event now lists `questGroups` (parallel mission chains, a weekly premium chain and Battle Pass missions that pay event currency) instead of one `questId` chain, and its crates pay fixed shards. Since the 1.45 bump (#354) the catalog serves 1.45 events with no missions, so the HRE planner can't count mission currency or track chains. The planner rework (HRE payoff core, planned in the "HRE planner rework brainstorm" doc) needs the chains served, and needs each event's tracking number to find its paid offers in the `offers` dataset (#356).

Companion change: `hre-mission-chains` in `tacticus-planner-apps`. This API half applies first.

## What Changes

- Each `hre` record gains `trackingEventNumber` (the game's `trackingEventNumber`, the number HRE offer ids end with), `chains` and `battlePass`.
- `chains`: the event's own missions from each quest group it lists, split into chains along `successorQuests`. Each chain has `id` (the head quest's name without `hre<N>_` and `_q1`, e.g. `free_chain_1`, `bonus_chain`, `premium_chain_week1`), `group`, `category`, `premium` and `missions` in the existing mission shape.
- `battlePass`: the event currency the Battle Pass groups the event lists pay: `dailyCurrency` (one amount per daily difficulty, small to large) and `weeklyPremiumCurrency` (per weekly premium mission).
- Chest shop entries gain `rewards` (every reward of the chest, as the game's strings), so the client can show the Legendary XP books, Mythic XP and orbs the last crates pay.
- `missions` stays the pre-1.45 single chain; a 1.45 event serves it empty.

## Capabilities

### Modified Capabilities

- `hre-dataset`: chains, Battle Pass currency, tracking number, chest rewards.

## Impact

- `TacticusPlanner.GameCatalog`: `Hre.cs` models, `HreDenormalizer`, `HreValidation` (chain task heroes and factions), tests. The `hre` dataset hash and the derived `schemaHash` move.
- `artifacts/openapi`: the new fields.
