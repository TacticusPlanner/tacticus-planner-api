## Why

A pending Leader or Co-Leader is told "A leader hasn't confirmed your Planner account yet" and that a key confirms them "only while the guild has no confirmed leader", but not who that confirmed leader is or where they confirm others, so it feels like a dead end (UserJot REQ-292, apps#1033). The client can't tell them, because the guild response doesn't say which members are verified leaders.

## What Changes

- Registered guild responses (`GET guild`, register, sync, development role) carry `confirmedLeaderMemberIds`: the guild member ids of the verified Leader and Co-Leaders, in roster order. The client shows their names to a pending caller.

## Capabilities

### Modified Capabilities

- `guild-member-verification`: "Callers can see where they stand" adds `confirmedLeaderMemberIds`.

## Impact

`RegisteredGuildResponse` gains `confirmedLeaderMemberIds` (array of GUIDs, additive). Companion apps change: `clarify-guild-claim-confirmation` in `tacticus-planner-apps`. No migration.
