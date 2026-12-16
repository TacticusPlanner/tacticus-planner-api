# offers-dataset Specification

## Purpose

Defines the served `offers` catalog dataset: every real-money offer of the datamine, battle pass free tracks and the shop's Blackstone, currency and free products, with their rewards priced in Blackstone, which the Library › Offers page reads.

## Requirements

### Requirement: The offers dataset serves one record per real-money product

The catalog SHALL serve `offers` at `/api/v1/game-catalog/offers` in the standard dataset envelope and list it in the manifest. It SHALL hold one record per entry of the datamine `shop/realMoneyProducts.json` (plus the free tracks and shop products below), ordered by `category`, then `id` (ordinal).

Each record SHALL carry:

- `id` (string): the product id as the datamine names it
- `category` (string): the game's `category`
- `priceUsdCents` (int): the game's `price`
- `eventKind` (string, nullable): `heroReleaseEvent` for `HRE Offers` whose id ends `_w<week>_<number>[_<suffix>]`, `questEvent` for an id `realMoneyProduct_lhe_adventure_bundle_<number>[_<suffix>]`, `battlePass` for `product_bp_<number>[_<suffix>]`; otherwise null
- `eventNumber` (int, nullable): the `<number>` above (the event's `trackingEventNumber`); null when `eventKind` is null
- `eventWeek` (int, nullable): the `<week>` of a Hero Release Event offer; otherwise null
- `rewards` (list): `{ type (string), min (int), max (int), bs (number, nullable: Blackstone per unit, null when unpriced), basis (string), via (string, nullable), icon (string, nullable: the `icon` of the `loot/dropTables.json` table the reward type names, a sprite under the datamine's `droptables/`; null for any other reward) }` in the product's reward order, with expansions in place of the reward they replace
- `valueBs` (number): the sum over priced rewards of `bs` × (`min` + `max`) / 2, rounded to 2 decimals

#### Scenario: A Blackstone pack

- **WHEN** the dataset is read
- **THEN** `realMoneyProduct_gems_004` has category `Blackstone`, `priceUsdCents` 1999, one reward `gems` 2600..2600 at `bs` 1 with basis `market`, and `valueBs` 2600

#### Scenario: A Hero Release Event bundle names its event and week

- **WHEN** the dataset is read
- **THEN** `realMoneyProduct_hreBundle_w2_47_SHD` has `eventKind` `heroReleaseEvent`, `eventNumber` 47 and `eventWeek` 2

#### Scenario: A random upgrade carries the game's icon for it

- **WHEN** the dataset is read
- **THEN** a reward `upgradesMythic` has `icon` `ui_icon_droptable_upgrade_mythic`, and a reward `gems` has `icon` null

### Requirement: Every reward names the basis of its price

`basis` SHALL be one of `market` (a Blackstone shop price), `projected` (priced from a similar item), `currency` (a shop currency's rate), `chest` (the average contents of a `loot/chests.json` chest), `dropTable` (the expected value of a `loot/dropTables.json` table), `unpriced` (left unpriced on purpose) or `unknown` (no rule, chest or drop table names it). `bs` SHALL be null exactly when `basis` is `unpriced` or `unknown`.

#### Scenario: A rule-priced reward

- **WHEN** an offer pays `gems`
- **THEN** the reward has `bs` 1 and basis `market`

### Requirement: Rewards are priced by the curated rules

Each reward type SHALL be priced by the first rule of `Data/curated/blackstone-prices.json` whose `pattern` (a regular expression) matches the whole type, giving its `bs` and `basis`. A rule with a null `bs` SHALL leave the reward unpriced (basis `unpriced`). A rule with `per` `unlockShard` SHALL multiply its `bs` by the unlock shard cost of the unit named by the pattern's `unit` group (the unit's starting rarity in `unlock-shard-costs`).

#### Scenario: Event points stay unpriced

- **WHEN** an offer pays `tieredRewardPoints_squig_smash_tier_low:20`
- **THEN** the reward has `bs` null and basis `unpriced`, and adds nothing to `valueBs`

### Requirement: Chests and drop tables no rule names are priced from their contents

When no rule matches, a type that is a chest of `loot/chests.json` SHALL be priced at the average over the chest's entries of the sum of their priced rewards (basis `chest`), and a type that is a drop table of `loot/dropTables.json` SHALL be priced from its entries (`amountMin`, or the midpoint of `amountMin`..`amountMax`, times the entry's price): the weight-averaged value for `randomRoll`, `urnOfBalls`, `mercy` and `powerLevel`, the sum for `dropAll`, and the highest entry for `draft` (basis `dropTable`). Unpriced entries SHALL count 0; a chest or drop table none of whose entries has a price SHALL be unpriced with basis `unpriced`. Any other type SHALL be unpriced with basis `unknown`, and every such type the offers reach, nested in a chest or drop table or not, SHALL be listed by the compiler so a test can require none.

#### Scenario: A random-rarity orb roll is its expected value

- **GIVEN** `orbsUncommonToLegendary` rolls Uncommon, Rare, Epic and Legendary orbs at weights 60, 45, 30 and 15 and no rule names it
- **THEN** it is priced at the weighted average of those orbs' prices with basis `dropTable`

#### Scenario: A draft of event points only is unpriced

- **GIVEN** `draft_HSE_emperor_dark_gods_tier_low` drafts only `tieredRewardPoints_*` types, which the rules leave `unpriced`
- **THEN** it has `bs` null and basis `unpriced`, not 0

### Requirement: A Quest Bundle's bonus is expanded into its hero's shards

`lhe_bundle_bonus` on a Quest Event bundle SHALL be replaced by `shards_<featuredHero>` with `min` = `max` = shards per medal × 3 × the quest's battle count, taken from the `liveEvents/linearHeroEvent.json` quest with the product's `trackingEventNumber`, and `via` `lhe_bundle_bonus`. When no quest has that number, or the quest's bundle bonus pays nothing, the reward SHALL stay as it is, priced by the rules (the curated list names the bonus types `unpriced`).

#### Scenario: A Quest Bundle pays its hero's shards

- **GIVEN** the quest with `trackingEventNumber` 91 features `orksWeirdboy`, pays 2 shards per medal and has 17 battles
- **THEN** `realMoneyProduct_lhe_adventure_bundle_91` has the reward `shards_orksWeirdboy` 102..102 with `via` `lhe_bundle_bonus` instead of `lhe_bundle_bonus`

### Requirement: Battle pass premium tracks are expanded into their rewards

`battlePassPremium` and `battlePassExtraPremium` on a `product_bp_<N>` offer SHALL be replaced by the rewards of the `premium` and `extra_premium` track of the `liveEvents/battlePass.json` entry whose `trackingEventNumber` is N (from `loot/tieredProgressRewards.json`), summed per type in first-seen order, each with `via` set to the replaced type. When no battle pass has that number, or its track pays nothing, the reward SHALL stay as it is, priced by the rules (the curated list names the bonus types `unpriced`).

#### Scenario: Battle pass premium lists its track

- **GIVEN** battle pass `battlepass_a` has `trackingEventNumber` 44
- **THEN** `product_bp_44`'s rewards are the summed rewards of `battle_pass_bp_a_premium`, each with `via` `battlePassPremium`

### Requirement: The curated price list holds together

The load SHALL fail when the curated price list has other than one record, a rule has an empty or invalid pattern, a negative `bs`, an unknown `basis` (one of `market`, `projected`, `currency`, `unpriced`), a `bs` with basis `unpriced` or a null `bs` with another basis, a `per` other than `unlockShard`, or a `per` rule without a `unit` group.

#### Scenario: An unpriced rule with a price fails the load

- **WHEN** a rule has basis `unpriced` and `bs` 5
- **THEN** the catalog compile fails naming the rule's pattern

### Requirement: Battle pass free tracks are served as free offers

For each battle pass number that has a real-money offer in the dataset and a free track (`progressRewardId` ending `_free`), the dataset SHALL also serve `product_bp_<number>_free`: category `Battle Pass`, price 0, `eventKind` `battlePass` with that number, the free track's stage rewards summed per type with `via` `battlePassFree`, and `cost` of type `free`, amount 0, `bs` 0.

#### Scenario: Free track

- **WHEN** battle pass 44 has a premium offer and a free track paying 3 then 4 Blackstone
- **THEN** `product_bp_44_free` is served with one reward of 7 Blackstone and a value of 7

#### Scenario: No pass on sale

- **WHEN** battle pass 43 has a free track but no offer
- **THEN** no free offer is served for it

### Requirement: Shop products are served with their cost

The dataset SHALL also serve every `shop/products.json` product that pays a reward, with `priceUsdCents` 0 and `cost` {`type`, `amount`, `bs`}: the currency it costs, the amount, and that amount priced in Blackstone by the curated rules (null when the currency has no price, 0 when the amount is 0). Real-money offers SHALL have `cost` null.

#### Scenario: Blackstone product

- **WHEN** a product costs 125 `gems` and pays 30 Blackstone
- **THEN** it is served with cost (`gems`, 125, 125) and a value of 30

#### Scenario: Product with no reward

- **WHEN** a product pays nothing (`product_empty_free`)
- **THEN** it is not served

### Requirement: A shop product pays its chest's contents

A chest product whose chest has one variant SHALL pay that variant's rewards; one whose chest has several SHALL pay the chest, priced at its average. A product reward with no amount SHALL pay one.

#### Scenario: Seasonal event chest

- **WHEN** a seasonal event chest product opens a chest with one variant paying 50 and 20 Blackstone
- **THEN** the offer pays those two rewards

### Requirement: Shop products are categorised by what they cost

A shop product's category SHALL be `Blackstone Week` for Blackstone Week's calendar; for `gems`, `Free Gifts` at 0, `Blackstone Chests` for a chest and `Blackstone Shop` otherwise; `HRE Crates`, `LE Chests`, `Loyalty Shop` or `Seasonal Event Chests` for those currencies (free or not); else `Currency Shop`. An HRE crate SHALL carry the `heroReleaseEvent` kind and the event's `trackingEventNumber`, read from `hero_release_event_<index>`.

#### Scenario: HRE crate

- **WHEN** `product_hre_progress_chest_2_05` costs `hreCurrency` and `hero_release_event_2` is event 46
- **THEN** it is served in `HRE Crates` with event `heroReleaseEvent` 46

### Requirement: A subscription pays its daily delivery every day it runs

A `subscription_<id>` reward found in `gameconfig/subscriptions.json` SHALL be expanded into each of that subscription's daily rewards, with an amount of the daily amount times its `duration` in days, `via` set to the subscription id and `days` set to the duration. A subscription without a duration SHALL fail the build; one missing from the file SHALL stay unexpanded and be priced by its rule.

#### Scenario: Blackstone subscription

- **WHEN** a product pays `gems:200` and `subscription_gems001:1`, and that subscription delivers `gems:60` for 30 days
- **THEN** its rewards are 200 Blackstone and 1,800 Blackstone with `days` 30, and its value is 2,000 Blackstone

#### Scenario: Unknown subscription

- **WHEN** a product pays a subscription that `subscriptions.json` does not list
- **THEN** that reward is served as itself, unpriced
