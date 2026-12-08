## 1. Battle boards dataset

- [x] 1.1 Add every board a served battle uses (`boards/<boardId>.json`) to `Data/datamine/files.txt`, pull them from the pinned datamine, and verify `DatamineSourceTests` passes.
- [x] 1.2 Add `spawnPointsSet` to the LE battle, Incursion battle and raid encounter records and `boardId` + `spawnPointsSet` to campaign battles, read from the raw configs (0 when absent).
- [x] 1.3 Add the served `GameCatalogBattleBoard` shapes, register `battle-boards` (`GameCatalogDatasets`, `GameCatalogServedViews`, `PropertiesByDataset`), build it after the battle views with the board reading shared with `GuildWarDenormalizer`, and validate every served battle's board and spawn set per the spec.
- [x] 1.4 Tests: `PVP_desert_10`'s record matches the `guild-war` map; a shared board is served once; unused boards are not served; the load failures (missing board file, spawn set out of range, off-grid spawn); the allowlist names exactly the boards served battles use; the new fields on each battle kind.
- [x] 1.5 Promote the manifest snapshot and verify the regenerated `artifacts/openapi` has the board types and the new fields; hand the contract to the `battle-boards-for-all-modes` apps change.
