## MODIFIED Requirements

### Requirement: Tacticus key submissions are reported

The system SHALL report `tacticus_account_connected` for every Tacticus API key submitted through the account settings or the V1 import, with `source` (`settings`, `v1_import`), `outcome` (`ok`, `rejected`) and `is_first`, true when the account had no key before. The event SHALL NOT contain any part of the key.

#### Scenario: A key is rejected

- **WHEN** a caller submits a Tacticus API key that the Tacticus API does not accept
- **THEN** `tacticus_account_connected` is reported with `outcome` `rejected`

#### Scenario: Only the user id conflicts

- **WHEN** a caller changes only their Tacticus user id to one another profile uses
- **THEN** no `tacticus_account_connected` event is reported

## ADDED Requirements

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
