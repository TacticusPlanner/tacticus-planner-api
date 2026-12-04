## MODIFIED Requirements

### Requirement: Confirmed leaders change the levels

`PUT guild/raid-access` with `{ revision, officer, member }` SHALL store both levels for the caller's guild, record the time and the caller's guild player as the last change, increase the Guild Raid settings `revision` (the levels are part of the settings, see `guild-raid-settings`), and answer 200 with the stored `raidAccess`, the caller's `callerRaidAccess` and the new `revision`. Only a verified Leader or Co-Leader SHALL change them. It SHALL answer:

- 400 when `revision` is missing, or either level is missing or not one of the four values, storing nothing;
- 403 `guildVerificationRequired` for any other caller, storing nothing;
- 404 when the caller's profile is not provisioned;
- 409 `guildNotLinked` when no registered guild is linked to the caller;
- 409 `concurrency` when `revision` is not the stored settings revision, storing nothing.

A roster sync SHALL NOT make the write fail. It SHALL NOT call the Tacticus API. A change SHALL apply to the next read; nothing a caller already read is recalled.

#### Scenario: Leader opens the guild to Members

- **GIVEN** a verified Leader who read the settings revision
- **WHEN** they send `PUT guild/raid-access` with that revision, Officer `WholeGuild` and Member `WholeGuild`
- **THEN** the response is 200 and a verified Member's next `GET guild` reads `callerRaidAccess` `WholeGuild`

#### Scenario: Officer tries to change the levels

- **GIVEN** a verified Officer
- **WHEN** they send `PUT guild/raid-access`
- **THEN** the response is 403 `guildVerificationRequired` and the levels are unchanged

#### Scenario: Unknown level

- **WHEN** a verified Co-Leader sends Member `everyone`
- **THEN** the response is 400 and the levels are unchanged

#### Scenario: Stale revision

- **GIVEN** settings at revision 1 after another leader's save
- **WHEN** a verified Leader sends the levels with revision 0
- **THEN** the response is 409 `concurrency` and the levels are unchanged
