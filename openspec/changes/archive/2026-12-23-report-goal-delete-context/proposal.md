## Why

From Dec 15 to 23, 2026 the API reported 7,624 `goal_deleted` events and no completion. 1,909 of those goals were deleted the day they were made, and 72 players deleted 10 or more within a minute. The event carries `goal_type`, `entity_type`, `status` and `days_open`, so it can't say whether players clear goals they reached or abandon them, nor whether they delete one goal or a selection.

## What Changes

- `goal_deleted` gains `attainment` (`reached`, `not_reached`, `unknown`) and `source` (`row_menu`, `reached_card`, `bulk`, `unknown`).
- `DELETE goals/{goalId}` accepts optional `attainment` and `source` query parameters, because only the client knows both. They feed the event and nothing else: a missing or unrecognised value reports `unknown` and the goal is deleted as before.
- Deleting a project with its goals keeps reporting only `project_deleted`.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `product-analytics-events`: the "Goal outcomes are reported" requirement.

## Impact

- `ProductEvents.cs`, `ProductEventValueParser.cs`, `DeleteGoalEndpoint.cs`, the binding options in `Program.cs`, and the OpenAPI document. The contract change is additive: deployed clients send neither parameter and keep working.
- Companion change in `tacticus-planner-apps`: the Goals page sends both values. The API merges first.
- No migration, and no extra event volume.
