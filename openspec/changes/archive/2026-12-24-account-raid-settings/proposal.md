# Account raid settings

## Why

V1 kept the raid order, the location strategy and a custom location matrix with the account, and every plan followed them. V2 has only quick chips on Raids that one browser remembers, so goal dates ignore them (TacticusPlanner/tacticus-planner-apps#637, #1079).

## What Changes

- `preferences` accepts `PlanCombineGoals` and `PlanFewerRaids`, both off by default.
- User settings carry `excludedRaidLocations`: the campaign types no plan may use for a material rarity or for shards. Empty by default, so no plan changes on release.
- The V1 import's `planningSettings` part also brings the raid order, "fewest raid tickets" and the custom matrix.

## Impact

- `UserPreferences`, `UserSettingsData`, the settings endpoints, the V1 import and the OpenAPI artifact.
- One empty migration that records the new JSON property.
- The API only stores the choices; `tacticus-planner-apps` computes the plans and deploys after this.
