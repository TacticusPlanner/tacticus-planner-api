## Context

The doc "Blackstone value of paid offers" settles the formula and the prices: an offer's value is the sum of quantity × Blackstone price per unit; Blackstone converts to dollars at 130 BS per $ (the $19.99 pack). Prices come from the game's Blackstone shops (market), from a similar item the game sells (projected, mostly via the Rogue Trader at 8.75 BS per currency), or from shop medians (currencies). Unknown rewards (event points, EcBonus rewards, quest tokens, game-mode energy) stay unpriced rather than guessed.

The companion apps change `add-offers-value` reads the served `offers` dataset for the Library › Offers page. A later apps change re-prices shards, energy and need per player ("For you"); it works from the same served rewards.

## Goals / Non-Goals

- Goals: serve every real-money offer with list-price Blackstone values the client can show as-is; keep the price rules in one reviewable curated file; let the client re-price a reward without re-deriving it (each reward keeps its type and amount).
- Non-Goals: knowing which offers are live (the datamine has no schedule); per-player pricing (client); dollar conversion (the client applies the 130 BS per $ rate).

## Decisions

- **One served structure.** `offers` carries the priced rewards and the total; there is no separate served price table. The curated file is compile-time only, so prices change with a content-only change (only the `offers` hash moves).
- **Rules are ordered regular expressions.** The first rule whose pattern matches the whole reward type wins. Ordered regexes express the game's id families (`upgHpR012` vs `upgHpR012C`, `shards_<unit>` vs `Shards<pool>`) that a glob cannot, and first-match keeps precedence explicit in the file.
- **Fallbacks after the rules.** A type no rule names is priced as a chest (`loot/chests.json`: average over the chest's variants of the sum of its rewards) or a drop table (`loot/dropTables.json`: `randomRoll`, `urnOfBalls`, `mercy` and `powerLevel` take the weighted average, `dropAll` the sum, `draft` the best pick). Anything else is unpriced with basis `unknown`; a catalog test fails on shipped `unknown` types, naming them, so a datamine bump adds a rule for each.
- **Expansions.** `lhe_bundle_bonus` becomes `shards_<featured hero>` × (shards per medal × 3 medals × battles) from the quest whose `trackingEventNumber` is the product's number. `battlePassPremium` / `battlePassExtraPremium` on `product_bp_<N>` become the summed rewards of the `premium` / `extra_premium` track of the `liveEvents/battlePass.json` entry with `trackingEventNumber` N. Expanded rewards carry `via` (the original type) so the client can say where they come from.
- **Hero unlocks** (`hero_<unit>`) are priced as the unit's unlock shards × the shard rule's price.
- **Ranges** (`type:min-max`) count at their midpoint in the offer total.

## Risks / Trade-offs

- Dataset size: about 3,200 offers is a large dataset (about 1.5 MB uncompressed), in line with `campaign-battles`. Clients sync it like any other dataset.
- Curated prices drift when the game changes shop prices; the curated file names its source per rule so a refresh is a review of one file.
