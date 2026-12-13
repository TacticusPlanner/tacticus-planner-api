## Why

The game already ships an Adamantine II → III rank-up row for every character, but each of its six slots is a "Coming soon" placeholder upgrade (`upgHpECS`, `upgHpCS`, `upgDmgECS`, `upgDmgCS`, `upgArmECS`, `upgArmCS`) with no recipe. Everything else about Adamantine III is already in the datamine: the slots' XP levels (60 to 65), the XP curve to level 65, the Mythic cap at Adamantine III and the rank icon. Players want to plan for A3 now. Some extrapolate the upgrades themselves and hack them into V1 as "Specific upgrade material" goals, which import into V2 as unrelated goals. The planner should ship one prediction itself, clearly marked as unconfirmed, so A3 works as a normal Rank goal.

## What Changes

- The served `characters` dataset predicts a rank-up row the game ships with placeholder slots: each placeholder slot takes the upgrade in the same slot of the previous row, and the row gets `predicted: true`. At datamine `v1.44.648.3152` this is the `Adamantine2` row (A2 → A3) of all 121 characters, which therefore repeats the character's own `Adamantine1` row (A1 → A2).
- `rankUpUpgrades[]` gains an optional `predicted` boolean, present (true) only on a predicted row. Every other row is unchanged.
- The raw characters keep the game's placeholder ids, so unit power and reference validation still see the game's data.
- When a datamine reveals the real upgrades, the row has no placeholders, is served as the game ships it, and `predicted` disappears. No code change is needed.
- The build fails when a placeholder cannot be predicted (the first row, or the previous row's slot is a placeholder too).

Companion change: `predict-adamantine-three-rank-up` in `tacticus-planner-apps` puts Adamantine III back on the rank ladder and marks it "Unconfirmed" wherever a predicted row is used.

## Capabilities

### Modified Capabilities

- `characters-dataset`: rank-up rows with placeholder upgrades are served as a marked prediction.

## Impact

- `Denormalization/PredictedRankUps.cs` (new), `CharacterDenormalizer.cs`, `GameCatalogCompiler.cs`, `Models/Units.cs` (`GameCatalogCharacterRankUp.Predicted`).
- The public catalog manifest snapshot: the `characters` hash and the derived `schemaHash` move.
- OpenAPI: `GameCatalogCharacterRankUp` gains the nullable `predicted`. Additive; the deployed apps build ignores it.
- API consumers of the served character views (Upgrade goal bounds, rank material lookups, V1 goal import) see the predicted row, so an A3 Rank or Upgrade goal validates against real upgrades.
- No database change or migration.
