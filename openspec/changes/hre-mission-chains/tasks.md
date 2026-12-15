## 1. Dataset

- [ ] 1.1 Bind `trackingEventNumber`; add `GameCatalogHreChain`, `GameCatalogHreBattlePass` and chest `rewards` to the models.
- [ ] 1.2 Read the chains and Battle Pass currency from the event's `questGroups`, and verify denormalizer tests on made-up groups (two events in one group, a broken chain, a premium chain) and invariants on the shipped data.
- [ ] 1.3 Validate chain task heroes and factions like mission tasks, and verify a validation test.
- [ ] 1.4 Verify the promoted manifest snapshot and the regenerated `artifacts/openapi`, and hand the contract to the apps change.
