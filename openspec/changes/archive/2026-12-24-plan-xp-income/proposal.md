## Why

Goals show the XP books they need but no date for them, so a Rank goal can look done weeks before its levels are (TacticusPlanner/tacticus-planner-apps#663, #668). V1 had an XP income page.

## What Changes

- User settings carry `xpIncome`: XP per day the player typed, the calculator's saved answers, or neither (the default).
- A Character Rank or Ability goal can be marked `manualXp`, so it claims no XP books.
- Import from V1 brings its XP income with the planning settings, and "Manually farm XP" with Rank goals.

## Impact

- `UserSettingsData`, the settings endpoints, the goal config, one empty migration, the V1 import and the OpenAPI artifact.
- Companion change of the same name in `tacticus-planner-apps`; this one deploys first.
