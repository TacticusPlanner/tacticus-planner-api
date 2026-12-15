## 1. Offers dataset

- [ ] 1.1 Add `liveEvents/battlePass.json` and `loot/dropTables.json` to `Data/datamine/files.txt` and pull them at the pinned tag.
- [ ] 1.2 Add the curated `blackstone-prices.json` with the doc's market, projected, currency and unpriced rules, and validate it.
- [ ] 1.3 Add the `Offers` models, `OfferPricing` (rules, chests, drop tables, unlock shards) and `OffersDenormalizer` (event links, bundle bonus and battle pass expansion, totals); register `offers` in `GameCatalogDatasets.Served` and the served views.
- [ ] 1.4 Verify denormalizer tests for a Blackstone pack, an HRE offer's event link, a drop-table roll, an unpriced reward, the Quest Bundle bonus and battle pass premium, and a test that lists reward types with basis `unknown`.
- [ ] 1.5 Add the `offers` endpoint, and verify an endpoint test and the promoted manifest snapshot.
- [ ] 1.6 Verify the regenerated `artifacts/openapi` and hand the contract to the apps change.
