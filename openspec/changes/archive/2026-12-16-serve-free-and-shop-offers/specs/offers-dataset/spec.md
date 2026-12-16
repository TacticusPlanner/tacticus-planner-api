## ADDED Requirements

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
