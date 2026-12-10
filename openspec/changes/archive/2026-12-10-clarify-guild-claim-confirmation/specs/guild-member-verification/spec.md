## MODIFIED Requirements

### Requirement: Callers can see where they stand

`GET guild` SHALL add to a registered guild: `callerClaimState` (`pending`, `verified` or `rejected`), `canManageMembers` (boolean), `pendingClaimCount` (integer, 0 unless the caller can manage members) and `confirmedLeaderMemberIds` (the `guildMemberId`s of the Leader and Co-Leaders whose claims are verified, in roster order; empty when there is none). Register and sync responses SHALL carry the same fields.

#### Scenario: Waiting member

- **GIVEN** a Member with a pending claim
- **WHEN** they read `GET guild`
- **THEN** the guild is returned as before with `callerClaimState` `pending`

#### Scenario: Who can confirm a waiting member

- **GIVEN** a guild whose Leader is verified and whose Co-Leader is pending
- **WHEN** a pending Member reads `GET guild`
- **THEN** `confirmedLeaderMemberIds` holds only the Leader's `guildMemberId`
