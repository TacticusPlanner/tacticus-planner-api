## 1. Spawn kind and enemy lineups

- [x] 1.1 Read `SpawnPointType` and `SecondarySpawn` from board files and serve `wave` on every `battle-boards` spawn; serve `bossPlatforms` from `BossPlatforms`.
- [x] 1.2 Add `GameCatalogBattleEnemy` (`id`, `ladderIndex`) and serve `enemyLineup` on campaign battles (the enemy teams of `units`, game order, ladder row as the grouped enemies use it), quest event battles (raw enemy order, `ProgressionIndex` or 1) and Incursion battles (`npcId:level` order).
- [x] 1.3 Tests: a Legendary Event board's two wave spawn points; a guild raid board's boss platforms; a campaign battle with two enemy teams (Octarius 45); a quest and an Incursion lineup that keep order and repeats.
- [x] 1.4 Promote the manifest snapshot and verify the regenerated `artifacts/openapi`; hand the contract to the `battle-board-enemies` apps change.
