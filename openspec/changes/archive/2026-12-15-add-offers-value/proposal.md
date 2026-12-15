## Why

Players want to know whether a paid offer is worth its price. Every offer in the game can be priced in Blackstone (BS), the game's universal currency, and Blackstone converts back to dollars at the price of a Blackstone pack. The research and the decisions behind the prices are in the "Blackstone value of paid offers" doc (https://claude.ai/artifact/LVrdNxkA8gPfTS73vB9iov). The datamine already holds every real-money offer and its rewards, so V2 can show all of them, unreleased ones too, with a Blackstone value on each.

Companion change: `add-offers-value` in `tacticus-planner-apps` (the Library › Offers page). This API half applies first.

## What Changes

- New served catalog dataset `offers`: one record per product of the datamine `shop/realMoneyProducts.json`, with its game category, US price in cents, the event it belongs to (Hero Release Event and Quest Event offers), and its rewards. Each reward carries its Blackstone price per unit and the basis of that price; each offer carries its total Blackstone value.
- Rewards that only name a bonus are expanded into what they pay: a Quest Bundle's `lhe_bundle_bonus` becomes the featured hero's shards for every medal, and a battle pass's `battlePassPremium` / `battlePassExtraPremium` become the rewards of that pass's track.
- A curated price list (`Data/curated/blackstone-prices.json`, compile-time only) holds the Blackstone price rules: market prices from the game's Blackstone shops, projected prices from similar items, shop currency rates, and the rewards left unpriced on purpose. Rewards no rule names are priced from `loot/chests.json` and `loot/dropTables.json` when they are a chest or a drop table.
- The datamine pin adds `liveEvents/battlePass.json` and `loot/dropTables.json`.

## Capabilities

### New Capabilities

- `offers-dataset`: the served `offers` catalog dataset, its shape, its Blackstone pricing and its derivation from the datamine.

### Modified Capabilities

None.

## Impact

- `TacticusPlanner.GameCatalog.Models`: new `Offers` models; `offers` joins `GameCatalogDatasets.Served` and the served views. The manifest gains one dataset and the derived `schemaHash` moves.
- `TacticusPlanner.GameCatalog.Compiler`: two datamine files join the allowlist; new `OffersDenormalizer` and `OfferPricing`; the curated price list.
- `TacticusPlanner.Api`: the `offers` catalog endpoint.
- `artifacts/openapi`: the new endpoint.
- No database change.
