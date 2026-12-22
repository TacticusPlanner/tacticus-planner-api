## ADDED Requirements

### Requirement: Account purge disconnects the account's apps

`DELETE account` SHALL delete every app connection of the profile, with its tokens, in the same transaction that deletes the profile.

#### Scenario: Connected app after deletion

- **GIVEN** a player with a connected app
- **WHEN** they delete the account
- **THEN** the app's next call answers 401 and no token or authorization of the profile is left
