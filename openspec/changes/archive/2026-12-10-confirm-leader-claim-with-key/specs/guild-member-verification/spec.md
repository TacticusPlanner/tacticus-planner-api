## ADDED Requirements

### Requirement: A working key confirms a pending leader

`POST /api/v1/guild/claim/confirm-with-key` SHALL take `guildApiToken` and, when the key answers for a registered guild whose fresh roster shows the caller as Leader or Co-Leader, save that roster as a sync does and verify the caller's pending claim by key, whether or not the guild has a verified leader. It SHALL NOT store the key or change who configured the guild's key. A verified claim SHALL stay verified.

#### Scenario: Co-Leader with an inactive confirmed leader

- **GIVEN** a guild with a verified Leader and a Co-Leader whose claim is pending
- **WHEN** the Co-Leader sends a working key of the guild
- **THEN** their claim is verified and the guild's stored key is unchanged

### Requirement: Key confirmation refuses what a key cannot prove

Key confirmation SHALL answer 400 for a blank key, a caller without a Tacticus user id, or a key whose guild is not registered; 403 when the caller is not on the key's roster as Leader or Co-Leader; and 403 `guildClaimRejected`, saving nothing, when the caller's claim is rejected. Upstream failures SHALL be answered as for registration.

#### Scenario: Member with the key

- **WHEN** a Member sends a working key of their guild
- **THEN** the response is 403 and their claim stays pending

#### Scenario: Rejected Co-Leader

- **GIVEN** a Co-Leader whose claim a verified leader rejected and who entered the id again
- **WHEN** they send a working key of the guild
- **THEN** the response is 403 `guildClaimRejected` and the claim stays rejected
