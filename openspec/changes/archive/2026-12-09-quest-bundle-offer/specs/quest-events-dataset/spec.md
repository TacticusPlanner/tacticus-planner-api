## ADDED Requirements

### Requirement: Each quest serves its Quest Bundle

Each quest SHALL serve `bundle: { priceCents, rewards, shardsPerMedal } | null`, read from the shop product `realMoneyProduct_lhe_adventure_bundle_<trackingEventNumber>` in `shop/realMoneyProducts.json`. `priceCents` is the product's `price`; `rewards` are its `rewards` as `{ type, min, max }` ranges without the `lhe_bundle_bonus` marker; `shardsPerMedal` is the featured hero's shard count in the quest's `offerBundleBonus.rewardsPerStar`. A quest with no matching product SHALL serve `bundle: null`.

#### Scenario: Parasite of Mortrex bundle

- **WHEN** `tyranParasite` (tracking number 92) is read
- **THEN** its `bundle` has `priceCents` 1999, `shardsPerMedal` 2 and `rewards` 3 Rare, 2 Epic and 1 Legendary Xenos orbs, 5 `summoningToken`, 6 `stamina_lhe` and 20 `raidTicket`
