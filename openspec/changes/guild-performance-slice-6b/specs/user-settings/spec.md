## ADDED Requirements

### Requirement: Players keep their own Tokens page view

User settings SHALL carry `guildRaidTokens: { colourBy, fullSpendAt, warnBelow }`:

- `colourBy` is `Thresholds` or `Gradient`.
- `fullSpendAt` and `warnBelow` are the player's own colour bands. They are both null while the player uses their guild's bands, or both set with 0 ≤ `warnBelow` ≤ `fullSpendAt` ≤ 200.

A profile with no stored value, including one whose settings predate the field, SHALL read `{ colourBy: Thresholds, fullSpendAt: null, warnBelow: null }`.

An update SHALL save it like the other optional fields:

- When `guildRaidTokens` is left out or null, the stored value is kept.
- When it is present, it replaces the stored value.
- It answers 400, storing nothing, when `colourBy` is missing, when only one band is set, or when the bands are out of order or out of range.

The value is account-wide and is not checked against a guild. Whether the bands apply is the client's call, made against the guild's `tokens.allowPersonalBands` (see `guild-raid-settings`).

#### Scenario: Default

- **WHEN** a profile with no stored settings reads its user settings
- **THEN** `guildRaidTokens` is `{ colourBy: Thresholds, fullSpendAt: null, warnBelow: null }`

#### Scenario: Own bands

- **WHEN** the profile saves `guildRaidTokens` `{ colourBy: Gradient, fullSpendAt: 25, warnBelow: 20 }` with the current revision
- **THEN** later reads return those values and the revision advances by one

#### Scenario: Back to the guild's bands

- **GIVEN** a profile with its own bands
- **WHEN** it saves `guildRaidTokens` `{ colourBy: Thresholds, fullSpendAt: null, warnBelow: null }`
- **THEN** later reads return null bands

#### Scenario: Older client omits it

- **GIVEN** a profile with its own bands
- **WHEN** an update without `guildRaidTokens` is saved
- **THEN** later reads still return the profile's bands

#### Scenario: One band only

- **WHEN** the profile saves `guildRaidTokens` with `fullSpendAt` 25 and `warnBelow` null
- **THEN** the response is 400 and nothing is stored
