## 1. Predicted rank-up rows

- [x] 1.1 Add the optional `predicted` to `GameCatalogCharacterRankUp`, omitted when null
- [x] 1.2 Add `PlaceholderUpgradeIds` and `PredictRankUps` and apply them in `BuildCharacters`
- [x] 1.3 Unit tests: full row, partly revealed row, untouched rows, two hidden ranks, first row
- [x] 1.4 Catalog test: every served character's `Adamantine2` row repeats its `Adamantine1` row and is predicted; raw characters keep the placeholders
- [x] 1.5 Promote the manifest snapshot (`characters` hash and `schemaHash`) and commit the regenerated OpenAPI artifact
