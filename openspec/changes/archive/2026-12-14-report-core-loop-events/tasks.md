## 1. Event model

- [x] 1.1 Add `ProductEvent` and its records, the bucket helpers, `IProductAnalytics.Report` (PostHog, null and recording implementations) and `ProductEventReporter`; verify unit tests that every record takes only enums and booleans, names and values are snake_case, and the buckets' edges.

## 2. Call sites

- [x] 2.1 Report `account_setup_completed`, `tacticus_account_connected` and `player_data_synced` from the display name, Tacticus integration, player sync and V1 import endpoints; verify integration tests for key then name, name then key, a rejected key, and first, repeat and refused syncs.
- [x] 2.2 Report `goal_created`, `goal_completed`, `goal_archived` and `goal_deleted`; verify integration tests for a goal lifecycle and a goal set.
- [x] 2.3 Report `project_created`, `project_archived` and `project_deleted`; verify an integration test for a project lifecycle.
