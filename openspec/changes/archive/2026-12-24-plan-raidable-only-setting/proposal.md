## Why

Players want every plan estimate to leave out campaign battles they can't raid yet, not only Dailies › Today (TacticusPlanner/tacticus-planner-apps#924). The choice has to be the same on every device, or the same goal would show different dates on a phone and a desktop, so it belongs in the account settings beside daily energy. The API needs to ship first so the web app can use it before Farsight's third run on 17 January 2027.

## What Changes

- The account `preferences` accept one new flag, `PlanRaidableOnly`, off by default.
- It is stored, read and saved like the existing preferences. The API stores the choice only; every plan is still computed in the web app.
- The OpenAPI artifact gains the new enum value.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `user-settings`: adds the `PlanRaidableOnly` preference.

## Impact

- `UserPreferences` (domain), `UserPreference` and its mapping (user-settings endpoint), and `artifacts/openapi/TacticusPlanner.Api.json`.
- No database migration: preferences are one bitmask inside the settings JSON, and existing rows read as off.
- Companion change: `plan-raidable-only-setting` in `tacticus-planner-apps`. This one applies and deploys first.
