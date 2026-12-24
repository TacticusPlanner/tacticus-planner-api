# product-analytics-events Specification

## Purpose

Defines the product events the API itself reports to the external analytics destination — moments that complete on the server and that the browser cannot observe or could misreport — along with the privacy floor those events must respect and the guarantee that analytics never affects the request that produced it.

## Requirements

### Requirement: A completed account registration is reported

The system SHALL report an `account_registered` event when an account is provisioned for a caller who did not previously have one. The event SHALL be reported at most once per account: a subsequent request by an already-provisioned caller SHALL NOT report it again.

#### Scenario: First access by a new user

- **WHEN** an authenticated caller with no existing account accesses the API for the first time and an account is provisioned for them
- **THEN** an `account_registered` event is reported, attributed to that account's analytics id

#### Scenario: Returning user does not re-report

- **WHEN** an authenticated caller who already has a provisioned account makes further requests
- **THEN** no further `account_registered` event is reported for that account

#### Scenario: Provisioning fails

- **WHEN** account provisioning does not complete successfully
- **THEN** no `account_registered` event is reported

### Requirement: A newly registered guild is reported

The system SHALL report a `guild_registered` event when a guild registration succeeds and results in a guild that was not previously registered for that profile. A successful re-registration that updates an already-registered guild SHALL NOT report the event, so the event measures adoption rather than repeated registration.

#### Scenario: A guild is registered for the first time

- **WHEN** a caller successfully registers a guild that was not previously registered for their profile
- **THEN** a `guild_registered` event is reported, attributed to that caller's analytics id

#### Scenario: Re-registering an existing guild

- **WHEN** a caller successfully re-registers a guild that is already registered for their profile
- **THEN** no `guild_registered` event is reported

#### Scenario: Registration is rejected

- **WHEN** a guild registration request fails validation, authorization, or the upstream call
- **THEN** no `guild_registered` event is reported

### Requirement: Reported events carry no personal or secret data

An event reported by the system SHALL identify the subject only by their analytics id. It SHALL NOT carry the account identifier, a display name, an email address, a Tacticus API key or user id, a guild name or other user-authored or free-text value, or any credential — whether as the event's identity or as one of its properties.

#### Scenario: Event properties exclude identifying values

- **WHEN** the system reports any product event
- **THEN** the event's identity is the analytics id, and none of its properties contain an account identifier, display name, email address, Tacticus API key, Tacticus user id, guild name, or other user-authored text

### Requirement: Analytics never affects the operation that produced it

Reporting an event SHALL NOT change the outcome, response, or observable timing behavior of the request that triggered it. If the analytics destination is slow, unreachable, or returns an error, the triggering request SHALL still succeed and return its normal response.

#### Scenario: The analytics destination is unreachable

- **WHEN** an operation that reports an event completes successfully while the analytics destination cannot be reached
- **THEN** the operation returns its normal successful response, and the failure is not surfaced to the caller

#### Scenario: Reporting does not block the response

- **WHEN** an operation reports an event
- **THEN** the operation's response is not delayed waiting for the analytics destination to acknowledge it

### Requirement: Analytics is inert when not configured

When no analytics destination is configured, the system SHALL run normally and SHALL NOT attempt to contact any analytics destination. Every behavior other than event reporting SHALL be unchanged, so that local development and automated tests neither require nor produce outbound analytics traffic.

#### Scenario: Running without analytics configuration

- **WHEN** the system starts with no analytics destination configured and an operation that would report an event is performed
- **THEN** the operation completes normally and no outbound analytics request is attempted

#### Scenario: Automated tests emit nothing

- **WHEN** the automated test suite exercises operations that report events
- **THEN** no outbound analytics request leaves the test process

### Requirement: Account setup completion is reported

The system SHALL report `account_setup_completed` once per account, when the account first has both a Tacticus API key and a chosen display name. Its `last_step` property SHALL be `name` when the name completed setup and `tacticus_key` when the key did.

#### Scenario: The name step finishes setup

- **WHEN** a caller whose account has a Tacticus API key but no chosen name saves a display name
- **THEN** `account_setup_completed` is reported with `last_step` `name`

#### Scenario: The key step finishes setup

- **WHEN** a caller whose account has a chosen name but no Tacticus API key saves a key that validates
- **THEN** `account_setup_completed` is reported with `last_step` `tacticus_key`

#### Scenario: Changing the name later

- **WHEN** a caller whose setup is complete changes their display name or key
- **THEN** no further `account_setup_completed` event is reported

### Requirement: Tacticus key submissions are reported

The system SHALL report `tacticus_account_connected` for every Tacticus API key submitted through the account settings or the V1 import, with `source` (`settings`, `v1_import`), `outcome` (`ok`, `rejected`) and `is_first`, true when the account had no key before. The event SHALL NOT contain any part of the key.

#### Scenario: A key is rejected

- **WHEN** a caller submits a Tacticus API key that the Tacticus API does not accept
- **THEN** `tacticus_account_connected` is reported with `outcome` `rejected`

#### Scenario: Only the user id conflicts

- **WHEN** a caller changes only their Tacticus user id to one another profile uses
- **THEN** no `tacticus_account_connected` event is reported

### Requirement: First and failed player-data syncs are reported

The system SHALL report `player_data_synced` for an account's first successful player-data sync (`outcome` `ok`, `is_first` true) and for every failed sync (`outcome` `key_refused`, `upstream_rejected` or `upstream_unavailable`), with `source` `sync` or `v1_import`. A successful sync of an account that already had player data SHALL NOT be reported.

#### Scenario: Repeat syncs

- **WHEN** an account that has synced before syncs again successfully
- **THEN** no `player_data_synced` event is reported

#### Scenario: The key is refused during a sync

- **WHEN** the Tacticus API refuses the stored key during a sync
- **THEN** `player_data_synced` is reported with `outcome` `key_refused`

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

### Requirement: Project outcomes are reported

The system SHALL report `project_created` for each created custom project (`has_target`, `is_first`), `project_archived` when a project becomes Archived, and `project_deleted` when a project is deleted (with `has_deleted_goals`). Archived and deleted projects SHALL carry `has_target`, `goal_count`, `goals_completed` and `days_open`, read before the change.

#### Scenario: Archiving a finished project

- **WHEN** a caller archives a project whose goals are all Completed
- **THEN** `project_archived` is reported with `goals_completed` `all`

### Requirement: Use of connected AI apps is reported

The system SHALL report `ai_app_connected` when an app collects the key of a connection a player approved, and `ai_app_disconnected` when a player disconnects an app that was connected. Access that ends because the app went unused, or with the account, SHALL NOT be reported. The system SHALL report `ai_app_tool_called` for every call of an MCP tool, with `tool` (the tool's name) and `outcome`: `ok`; `refused` when the tool answers why it can't help, as for a wrong filter or a player who never synced; or `failed`. All three SHALL carry `app` (`claude`, `claude_code`). They SHALL NOT carry the arguments or the result of a call.

#### Scenario: Which tools are used

- **WHEN** Claude Code calls `get_roster` and gets the roster
- **THEN** `ai_app_tool_called` is reported for the player with `app` `claude_code`, `tool` `get_roster` and `outcome` `ok`

#### Scenario: A wrong filter

- **WHEN** an app calls `get_roster` with a rank that does not exist
- **THEN** `ai_app_tool_called` is reported with `outcome` `refused` and without the rank

#### Scenario: An unknown tool

- **WHEN** an app calls a tool the server does not have
- **THEN** no event is reported

#### Scenario: Disconnecting twice

- **WHEN** a player disconnects an app and then disconnects it again
- **THEN** one `ai_app_disconnected` event is reported

### Requirement: Event properties are closed values

Every property of an event the system reports SHALL be a boolean or a value from a fixed list. A count or duration derived from the player's own data SHALL be reported as a bucket: `goal_count` as `none`, `one`, `two_to_five`, `six_to_twenty` or `over_twenty`; `days_open` as `under_one`, `one_to_six`, `seven_to_twenty_nine`, `thirty_to_eighty_nine` or `ninety_plus`; `goals_completed` as `none`, `some` or `all`.

#### Scenario: An event carries a goal count

- **WHEN** the system reports a project with 3 goals
- **THEN** its `goal_count` is `two_to_five`, never the number 3

### Requirement: Rejected Tacticus keys carry a reason

A `tacticus_account_connected` event with `outcome` `rejected` SHALL carry `reason`, one of `malformed`, `refused`, `missing_scope`, `in_use` or `upstream_unavailable`. An event with `outcome` `ok` SHALL NOT carry `reason`. A key that fails validation and is not a GUID SHALL be `malformed`, whatever Tacticus answered.

#### Scenario: Tacticus does not know the key

- **WHEN** a caller submits a key in the GUID format and Tacticus does not accept it (unknown, revoked or replaced) or returns no player for it
- **THEN** the event's `reason` is `refused`

#### Scenario: A key without the Player scope

- **WHEN** a caller submits a key that Tacticus knows but refuses for lacking the scope to read player data
- **THEN** the event's `reason` is `missing_scope`

#### Scenario: A value that is not a key

- **WHEN** a caller submits a value that is not a GUID and Tacticus does not accept it
- **THEN** the event's `reason` is `malformed`

#### Scenario: A key sent with a user id in use

- **WHEN** a caller submits a valid key together with a Tacticus user id another profile uses, so neither is saved
- **THEN** the event's `reason` is `in_use`

#### Scenario: Tacticus is unavailable

- **WHEN** Tacticus fails or times out while a submitted key is checked
- **THEN** the request fails with 503 and the event's `reason` is `upstream_unavailable`
