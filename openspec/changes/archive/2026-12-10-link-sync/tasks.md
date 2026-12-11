## 1. Storage

- [x] 1.1 `LinkSyncState` entity (profile id key, synced at, source, Link version, file written at, sections jsonb), EF configuration with cascade on profile delete, migration

## 2. Sync

- [x] 2.1 Request/response contract and validation (contract version, source, stars, tiers, alliances, duplicates)
- [x] 2.2 Catalog mapping: Incursion run-map nodes, regular campaign battle indices, Onslaught linear tiers
- [x] 2.3 Replace-by-section write into the overrides with hash and file-time dedupe, one retry on concurrency
- [x] 2.4 `POST link/sync` and `GET link/sync` endpoints

## 3. Tests and contract

- [x] 3.1 Mapper unit tests and endpoint integration tests (scenarios in the spec)
- [x] 3.2 OpenAPI artifact
