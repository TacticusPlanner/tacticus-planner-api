# account-purge Specification

## Purpose
Deleting a Planner account: what is removed with the profile, which guild-visible copies are cleared, and how the response reports whether the Entra sign-in account was also deleted.

## Requirements

### Requirement: Account purge removes guild-visible copies

`DELETE account` SHALL clear the guild-visible copies derived from the profile, in the same transaction that deletes the profile and every row it owns. These copies are the linked player name and the last-active-in-Planner time on the profile's guild-member row, the member's profile link and claim state, and, when the claim was verified, the name assigned to that player. Guildmates SHALL stop seeing them at once, without waiting for a guild sync. The guild's stored token, player records and raid hits are not affected.

#### Scenario: Guildmate no longer sees the purged name

- **GIVEN** profile A is linked to a guild member that a guildmate sees as "A's name"
- **WHEN** A sends `DELETE account`
- **THEN** the guildmate's next `GET guild` shows that member with no linked player name and no last-active time

#### Scenario: Assigned name of a verified account

- **GIVEN** A's claim is verified and a leader assigned the player a name
- **WHEN** A sends `DELETE account`
- **THEN** the player has no assigned name and no claim, and their hits remain

#### Scenario: Assigned name under a false claim

- **GIVEN** A's claim on a named player is pending
- **WHEN** A sends `DELETE account`
- **THEN** the player keeps the assigned name

### Requirement: Account purge reports whether the sign-in account was deleted

The 204 from `DELETE account` SHALL carry the `X-Sign-In-Account-Deleted` header:

- `true` only when the best-effort Microsoft Entra deletion actually removed the sign-in account;
- `false` when it was not requested, or when it did not happen.

The header SHALL be exposed to allowed cross-origin callers. The request SHALL stay idempotent.

#### Scenario: Sign-in deletion not requested

- **WHEN** the caller sends `DELETE account` without `deleteSignInAccount`
- **THEN** the response is 204 with `X-Sign-In-Account-Deleted: false`

#### Scenario: Sign-in deletion fails

- **GIVEN** the Entra deletion cannot be performed
- **WHEN** the caller sends `DELETE account?deleteSignInAccount=true`
- **THEN** the application data is deleted and the response is 204 with `X-Sign-In-Account-Deleted: false`

### Requirement: Account purge ends the account's sessions

`DELETE account` SHALL delete every sign-in session of the caller's issuer and subject, on all devices, in the same transaction that deletes the profile.

#### Scenario: Signed in on two devices

- **GIVEN** a player with sessions on a phone and a computer
- **WHEN** they delete the account on the phone
- **THEN** the next request from the computer answers 401

### Requirement: Account purge disconnects the account's apps

`DELETE account` SHALL delete every app connection of the profile, with its tokens, in the same transaction that deletes the profile.

#### Scenario: Connected app after deletion

- **GIVEN** a player with a connected app
- **WHEN** they delete the account
- **THEN** the app's next call answers 401 and no token or authorization of the profile is left
