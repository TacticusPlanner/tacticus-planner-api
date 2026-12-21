## Why

Together with the predicted Adamantine III upgrades (`predict-adamantine-three-rank-up`), players want to plan Machines of War past the game's ability cap. The game's MoW cost ladder stops at level 60, and each ability's recipes stop at level 61. The A3 placeholders' last slot needs XP level 65, so 65 is the next expected cap.

## What Changes

- `mow-upgrade-costs` adds rungs for levels 61 to 65 marked `predicted: true`. Each continues the last game step: +5,000 gold and +1 Mythic badge and forge badge per level (130,000 to 150,000 gold, 6 to 10 badges), with components and salvage at the last rung's (50, 0). The maintainer chose this rule over repeating level 60.
- Each served MoW ability's `recipes` are extended to 64 rows (levels 2 to 65) by repeating its last game row. Which levels are predicted is read from the cost ladder.
- A Mythic Machine of War's Ability goal is capped at the cost ladder's top level (65) instead of the game's 60. Characters keep 60.
- Game rungs and rows always win: a datamine that ships levels 61 to 65 replaces the prediction.

Companion change: `predict-adamantine-three-rank-up` in `tacticus-planner-apps`.

## Capabilities

### Modified Capabilities

- `mow-upgrade-costs-dataset`, `mows-dataset`, `goal-target-model`.

## Impact

- `Denormalization/PredictedMowLevels.cs` (new), `MowDenormalizer.cs`, `Models/Mows.cs` (`GameCatalogMowUpgradeCostView.Predicted`), `GoalTargetValidationService.cs`.
- Manifest: `mow-upgrade-costs` and `mows` hashes and `schemaHash` move. OpenAPI: nullable `predicted` on the cost rung. No migration.
