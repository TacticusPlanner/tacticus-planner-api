## ADDED Requirements

### Requirement: Account purge ends the account's sessions

`DELETE account` SHALL delete every sign-in session of the caller's issuer and subject, on all devices, in the same transaction that deletes the profile.

#### Scenario: Signed in on two devices

- **GIVEN** a player with sessions on a phone and a computer
- **WHEN** they delete the account on the phone
- **THEN** the next request from the computer answers 401
