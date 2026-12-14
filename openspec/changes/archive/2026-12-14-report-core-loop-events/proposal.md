## Why

The API reports only `account_registered` and `guild_registered`, so PostHog can count sign-ups but cannot tell whether a new player connected a Tacticus account, got their roster synced, or made a first goal, nor whether goals and projects are finished or dropped. The "PostHog events: best-practice audit for UX" doc (Dec 14 2026) chose to report these outcomes from the API, where they are stored and where ad blockers cannot drop them (rows 1, 2 and 2b, Decision "Do it").

## What Changes

- New API events, each attributed to the account's analytics id:
  - `account_setup_completed` (`last_step`: `name` or `tacticus_key`), once, when the account first has both a Tacticus key and a chosen name.
  - `tacticus_account_connected` (`source`: `settings` or `v1_import`; `outcome`: `ok` or `rejected`; `is_first`) for every submitted key.
  - `player_data_synced` (`source`: `sync` or `v1_import`; `outcome`: `ok`, `key_refused`, `upstream_rejected` or `upstream_unavailable`; `is_first`) for the first successful sync and every failed one. Repeat successes are not reported.
  - `goal_created` (`goal_type`, `entity_type`, `is_first`, `is_in_set`, `is_paused`), one per created goal.
  - `goal_completed` and `goal_archived` (`goal_type`, `entity_type`, `days_open`); archiving an already completed goal reports nothing.
  - `goal_deleted` (`goal_type`, `entity_type`, `status`, `days_open`) for a goal deleted on its own.
  - `project_created` (`has_target`, `is_first`) for a custom project.
  - `project_archived` and `project_deleted` (`has_target`, `goal_count`, `goals_completed`, `days_open`; delete adds `has_deleted_goals`).
- Event properties are closed values only: enums, booleans and buckets (`goal_count`: `none`, `one`, `two_to_five`, `six_to_twenty`, `over_twenty`; `days_open`: `under_one`, `one_to_six`, `seven_to_twenty_nine`, `thirty_to_eighty_nine`, `ninety_plus`; `goals_completed`: `none`, `some`, `all`).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `product-analytics-events`: the activation, goal and project events, and the closed-values rule for event properties.

## Impact

- `Features/Analytics`: `ProductEvent` (a closed set of sealed records taking only enums and booleans), `IProductAnalytics.Report`, and `ProductEventReporter`, which derives the analytics id and never lets a failure reach the request.
- Call sites: display name, Tacticus integration, player sync, V1 import, goal create / status / delete, project create / update / delete. `PlayerDataSyncResult.Success` gains `IsFirst`.
- No contract, schema or migration change. Volume: about 10k to 20k events a month.
