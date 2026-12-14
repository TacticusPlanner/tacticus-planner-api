## ADDED Requirements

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

The system SHALL report `tacticus_account_connected` for every Tacticus API key submitted through the account settings or the V1 import, with `source` (`settings`, `v1_import`), `outcome` (`ok`, `rejected`) and `is_first`, true when the account had no key before.

#### Scenario: A key is rejected

- **WHEN** a caller submits a Tacticus API key that the Tacticus API does not accept
- **THEN** `tacticus_account_connected` is reported with `outcome` `rejected`

### Requirement: First and failed player-data syncs are reported

The system SHALL report `player_data_synced` for an account's first successful player-data sync (`outcome` `ok`, `is_first` true) and for every failed sync (`outcome` `key_refused`, `upstream_rejected` or `upstream_unavailable`), with `source` `sync` or `v1_import`. A successful sync of an account that already had player data SHALL NOT be reported.

#### Scenario: Repeat syncs

- **WHEN** an account that has synced before syncs again successfully
- **THEN** no `player_data_synced` event is reported

#### Scenario: The key is refused during a sync

- **WHEN** the Tacticus API refuses the stored key during a sync
- **THEN** `player_data_synced` is reported with `outcome` `key_refused`

### Requirement: Goal outcomes are reported

The system SHALL report `goal_created` for each created goal (`goal_type`, `entity_type`, `is_first`, `is_in_set`, `is_paused`), `goal_completed` when a goal becomes Completed, `goal_archived` when a goal that was not Completed becomes Archived, and `goal_deleted` when a goal is deleted on its own (with its prior `status`). Completed, archived and deleted goals SHALL carry `days_open`.

#### Scenario: Archiving a completed goal

- **WHEN** a caller archives a goal that is already Completed
- **THEN** no `goal_archived` event is reported

#### Scenario: Creating a goal set

- **WHEN** a caller creates several linked goals in one request on an account with no goals
- **THEN** one `goal_created` event is reported per goal, each with `is_in_set` true, and only the first with `is_first` true

### Requirement: Project outcomes are reported

The system SHALL report `project_created` for each created custom project (`has_target`, `is_first`), `project_archived` when a project becomes Archived, and `project_deleted` when a project is deleted (with `has_deleted_goals`). Archived and deleted projects SHALL carry `has_target`, `goal_count`, `goals_completed` and `days_open`, read before the change.

#### Scenario: Archiving a finished project

- **WHEN** a caller archives a project whose goals are all Completed
- **THEN** `project_archived` is reported with `goals_completed` `all`

### Requirement: Event properties are closed values

Every property of an event the system reports SHALL be a boolean or a value from a fixed list. A count or duration derived from the player's own data SHALL be reported as a bucket: `goal_count` as `none`, `one`, `two_to_five`, `six_to_twenty` or `over_twenty`; `days_open` as `under_one`, `one_to_six`, `seven_to_twenty_nine`, `thirty_to_eighty_nine` or `ninety_plus`; `goals_completed` as `none`, `some` or `all`.

#### Scenario: An event carries a goal count

- **WHEN** the system reports a project with 3 goals
- **THEN** its `goal_count` is `two_to_five`, never the number 3
