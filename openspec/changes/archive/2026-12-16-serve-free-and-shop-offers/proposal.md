## Why

Severyn asked (Dec 16) for Library › Offers to include the free battle pass track, for a fair comparison with the paid tracks, and the free and non-money offers: what the game sells for Blackstone or event currencies and what it gives free. The offers dataset serves only real-money products.

## What Changes

- Each battle pass with a premium offer on sale also gets its free track as an offer, `product_bp_<number>_free`, priced 0, with the free track's rewards summed (via `battlePassFree`).
- Every `shop/products.json` product with a reward is served: bought with Blackstone (`gems`), an event currency, loyalty currency, or free (cost 0). A chest product with one variant pays that variant's rewards; one with several stays a chest priced at its average. Products with no reward are left out.
- A new nullable `cost` ({`type`, `amount`, `bs`}) says what a non-real-money offer costs and that cost in Blackstone; real-money offers keep `cost: null`. The free track's cost is type `free`.
- Categories for shop products: Blackstone Week, Free Gifts, Blackstone Chests, Blackstone Shop, HRE Crates, LE Chests, Seasonal Event Chests, Loyalty Shop.
- HRE crates (`product_hre_progress_chest_<index>_<n>`) carry their event's `trackingEventNumber`.
- New price rules: `hreShards` and `legendaryEventShards` at the 35 shard list price (projected); profile themes, battle pass XP, Crusade points and the redemption token unpriced.

## Capabilities

### Modified Capabilities

- `offers-dataset`: also serves free battle pass tracks and shop products, with their cost.

## Impact

- `OffersDenormalizer.cs`, `Offers.cs`, `GameCatalogCompiler.cs`, `blackstone-prices.json`, the OpenAPI artifact. 1.45: 3,181 real-money offers plus 3 free tracks and 1,211 shop offers (4,395).
- Additive field: older clients ignore `cost`, but they will list the new offers with a 0 price until the apps update.
