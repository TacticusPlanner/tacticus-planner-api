## MODIFIED Requirements

### Requirement: Goal outcomes are reported

The system SHALL report `goal_created` for each created goal (`goal_type`, `entity_type`, `is_first`, `is_in_set`, `is_paused`), `goal_completed` when a goal becomes Completed, `goal_archived` when a goal that was not Completed becomes Archived, and `goal_deleted` when a goal is deleted on its own (with its prior `status`, `attainment` and `source`). Completed, archived and deleted goals SHALL carry `days_open`.

`attainment` SHALL be `reached`, `not_reached` or `unknown`, and `source` SHALL be `row_menu`, `reached_card`, `bulk` or `unknown`, both as the client gave them on the delete request. A missing or unrecognised value SHALL be reported as `unknown` and SHALL NOT change the request's outcome.

#### Scenario: Archiving a completed goal

- **WHEN** a caller archives a goal that is already Completed
- **THEN** no `goal_archived` event is reported

#### Scenario: Creating a goal set

- **WHEN** a caller creates several linked goals in one request on an account with no goals
- **THEN** one `goal_created` event is reported per goal, each with `is_in_set` true, and only the first with `is_first` true

#### Scenario: Deleting a reached goal from its card

- **WHEN** a caller deletes a goal with `attainment` `Reached` and `source` `ReachedCard`
- **THEN** one `goal_deleted` event is reported with `attainment` `reached` and `source` `reached_card`

#### Scenario: Deleting without saying why

- **WHEN** a caller deletes a goal with neither `attainment` nor `source`, or with a value the system doesn't know
- **THEN** the goal is deleted, the response is 204, and `goal_deleted` is reported with `unknown` in place of each missing or unrecognised value
