## MODIFIED Requirements

### Requirement: The offers dataset serves one record per real-money product

The catalog SHALL serve `offers` at `/api/v1/game-catalog/offers` in the standard dataset envelope and list it in the manifest. It SHALL hold one record per entry of the datamine `shop/realMoneyProducts.json`, ordered by `category`, then `id` (ordinal).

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
