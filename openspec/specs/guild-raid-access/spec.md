# guild-raid-access Specification

## Purpose
Lets a guild's confirmed leaders decide how much of the guild's stored raid hits each role may read, and tells every caller what they may read.

## Requirements

### Requirement: Guilds store a raid access level per role

Each registered guild SHALL store a raid access level for Officers and one for Members. A level SHALL be exactly one of `None`, `Own`, `OwnAndAggregates` or `WholeGuild`:

- `None`: no hits and no aggregates;
- `Own`: the caller's own hits and figures, and the guild's average per enemy to compare them with, but no other guild figure;
- `OwnAndAggregates`: the caller's own hits and figures, and the guild's aggregates;
- `WholeGuild`: every hit and every player's figures.

A guild that never set a level SHALL read Officers `WholeGuild` and Members `OwnAndAggregates`. Leaders and Co-Leaders SHALL always have `WholeGuild`; their level SHALL NOT be stored or settable.

#### Scenario: Newly registered guild

- **WHEN** a guild registers
- **THEN** its levels read Officers `WholeGuild` and Members `OwnAndAggregates`

#### Scenario: Guild registered before this change

- **GIVEN** a guild registered before the levels existed
- **WHEN** any of its members reads `GET guild`
- **THEN** its levels read the defaults

### Requirement: The caller's effective level follows their role and claim

A caller's effective raid access SHALL be one of `None`, `Own`, `OwnAndAggregates`, `GuildAggregates` or `WholeGuild`, decided by their persisted role and their claim state:

| Claim | Leader or Co-Leader | Officer or Member |
|---|---|---|
| verified | `WholeGuild` | the guild's level for that role |
| pending | `GuildAggregates` | `GuildAggregates` when the role's level is `OwnAndAggregates` or `WholeGuild`, else `None` |
| rejected | `None` | `None` |

`GuildAggregates` SHALL mean the guild's aggregates without anything of the caller's own, since an unconfirmed claim does not prove whose hits those are. A caller with no link to the guild SHALL have no effective level.

#### Scenario: Confirmed Member with the defaults

- **GIVEN** a verified Member of a guild with the default levels
- **WHEN** they read `GET guild`
- **THEN** `callerRaidAccess` is `OwnAndAggregates`

#### Scenario: Member waiting for confirmation

- **GIVEN** a Member with a pending claim in a guild whose Member level is `WholeGuild`
- **WHEN** they read `GET guild`
- **THEN** `callerRaidAccess` is `GuildAggregates`

#### Scenario: Unconfirmed leader

- **GIVEN** a Co-Leader with a pending claim
- **WHEN** they read `GET guild`
- **THEN** `callerRaidAccess` is `GuildAggregates`

#### Scenario: Rejected claim

- **GIVEN** an Officer whose claim a leader rejected, who entered the same Tacticus user id again
- **WHEN** they read `GET guild`
- **THEN** `callerRaidAccess` is `None`

#### Scenario: Officer level lowered

- **GIVEN** a verified Officer of a guild whose Officer level is `Own`
- **WHEN** they read `GET guild`
- **THEN** `callerRaidAccess` is `Own`

### Requirement: Guild responses carry the levels

`GET guild`, register and sync responses SHALL carry `raidAccess`, an object with `officer` and `member` levels, and `callerRaidAccess`, the caller's effective level. Every linked member SHALL see both, whatever their claim state.

#### Scenario: Plain member sees the levels

- **GIVEN** a guild whose Officer level is `OwnAndAggregates`
- **WHEN** a pending Member reads `GET guild`
- **THEN** `raidAccess.officer` is `OwnAndAggregates`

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
