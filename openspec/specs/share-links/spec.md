# share-links Specification

## Purpose

Read-only links to one kind of a profile's data that anyone with the link can open without signing in, and the public read for the roster kind. The token, storage, owner endpoints and rate limit are shared by every kind; each kind adds its own public read and payload.

## Requirements

### Requirement: A profile holds at most one share link per kind

A share link SHALL belong to one profile and one kind. The only kind is `roster` (route segment `roster`, stored as `Roster`). A profile SHALL hold at most one link per kind. A link's token SHALL be 16 random bytes encoded as base64url without padding (22 characters). The token SHALL be stored encrypted, and links SHALL be found by the SHA-256 hash of the token.

#### Scenario: Two kinds are independent

- **GIVEN** a profile with a roster link
- **WHEN** a later kind's link is made
- **THEN** the roster link is unchanged

#### Scenario: Unknown kind

- **WHEN** a signed-in caller sends any `me/share-links/{kind}` request with a kind segment that is not `roster`
- **THEN** the answer is 404 and nothing is stored

### Requirement: The owner reads, replaces and turns off a share link

`GET me/share-links/{kind}` SHALL answer 200 with `kind`, `token` and `createdAt` (when the current token was issued) when the caller has a link of that kind, and 404 when not. `POST me/share-links/{kind}` SHALL mint a new token, replacing the token of an existing link of that kind, and answer 200 with the new link; the old token SHALL stop resolving at once. `DELETE me/share-links/{kind}` SHALL remove the link and answer 204, also when there was none.

#### Scenario: First link

- **GIVEN** a profile with synced player data and no roster link
- **WHEN** it sends `POST me/share-links/roster`
- **THEN** the answer is 200 with a 22-character token, and `GET me/share-links/roster` returns the same token

#### Scenario: New link replaces the old one

- **GIVEN** a roster link with token A
- **WHEN** the owner sends `POST me/share-links/roster`
- **THEN** the answer carries a token B different from A, `GET shared/roster/A` is 404 and `GET shared/roster/B` is 200

#### Scenario: Turning off

- **GIVEN** a roster link with token A
- **WHEN** the owner sends `DELETE me/share-links/roster`
- **THEN** the answer is 204, `GET me/share-links/roster` is 404 and `GET shared/roster/A` is 404

#### Scenario: Owner endpoints need sign-in

- **WHEN** an anonymous caller sends any `me/share-links/{kind}` request
- **THEN** the answer is 401

### Requirement: A roster link needs synced player data

`POST me/share-links/roster` SHALL answer 409 with `issueCode` `playerDataNotSynced` when the caller has no synced player data, and SHALL store nothing.

#### Scenario: Never synced

- **GIVEN** a profile without a player-data snapshot
- **WHEN** it sends `POST me/share-links/roster`
- **THEN** the answer is 409 `playerDataNotSynced` and the profile has no roster link

### Requirement: Anyone with a roster link reads the live roster

`GET shared/roster/{token}` SHALL need no sign-in. For a token that resolves to a roster link it SHALL answer 200 with `playerName` (the in-game name from the player-details chunk), `syncedAt` (the player data's last sync time) and `roster` in the `RosterSnapshotResponse` shape with `takenAt` equal to `syncedAt`, built from the owner's current characters and MoWs chunks. A malformed token, a token of no link, and a token whose owner has no player data SHALL all answer 404 with the same body.

#### Scenario: Live roster

- **GIVEN** a roster link with token A, and the owner's roster changes in a later sync
- **WHEN** anyone sends `GET shared/roster/A`
- **THEN** the answer carries the changed roster and the later `syncedAt`

#### Scenario: Malformed token

- **WHEN** anyone sends `GET shared/roster/not-a-token`
- **THEN** the answer is 404 without a database read

### Requirement: A shared roster carries nothing beyond the roster

A public roster read SHALL NOT read or return inventory, goals, teams, campaign or event progress, guild data, the Tacticus user id, the API key, the email or the profile's display name.

#### Scenario: Only roster fields

- **WHEN** anyone reads a shared roster
- **THEN** the body's only top-level fields are `playerName`, `syncedAt` and `roster`

### Requirement: Public share reads are not cached, not indexed and limited per client

Every answer of a public share read, 404 and 429 included, SHALL carry `Cache-Control: no-store` and `X-Robots-Tag: noindex`. Public share reads SHALL be limited to 60 per minute per client (configurable as `ShareLinks:PublicReadsPerMinute`), counted per API replica, by a limiter separate from the upstream limits. The client's address SHALL be the rightmost `X-Forwarded-For` entry, or the connection's remote address without one; an IPv4 address (IPv4-mapped IPv6 included) SHALL count as itself, and an IPv6 address SHALL count by its /64 prefix. Over the limit the answer SHALL be 429 with `Retry-After`.

#### Scenario: Over the limit

- **GIVEN** a client that made 60 public share reads in the current minute
- **WHEN** it makes another
- **THEN** the answer is 429 with `Retry-After`, `Cache-Control: no-store` and `X-Robots-Tag: noindex`

### Requirement: Share links follow the account lifecycle

Deleting the account SHALL delete its share links in the same transaction, so their tokens stop resolving at once.

#### Scenario: Account deleted

- **GIVEN** a roster link with token A
- **WHEN** the owner sends `DELETE account`
- **THEN** `GET shared/roster/A` is 404
