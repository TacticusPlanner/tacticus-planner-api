## Why

Goals show the XP books they need but no date for them, so a Rank goal can look done weeks before its levels are (TacticusPlanner/tacticus-planner-apps#663, #668). V1 had an XP income page.

## What Changes

- User settings carry `xpPerDay` (none by default) and the XP income calculator's answers, so a player types them once.
- A Rank goal can be marked "Manually farm XP", which leaves its levels out of the XP date.
- Import from V1 brings the XP income answers with the planning settings.

## Impact

- `UserSettingsData`, the settings endpoints, the goal config, one migration, the V1 import and the OpenAPI artifact.
- Companion change of the same name in `tacticus-planner-apps`; this one deploys first.
