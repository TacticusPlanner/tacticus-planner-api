## Why

A Co-Leader whose claim is pending can only be confirmed by a verified leader. When that leader is inactive or slow (Discord report on REQ-292, apps#1033), the Co-Leader is stuck: the stored key confirms someone only while the guild has no verified leader, and registering a new key is refused until they are confirmed. Only the guild's Leader and Co-Leaders can create a Guild API key in game, so a working key is the same proof the first leader gives.

## What Changes

- New `POST guild/claim/confirm-with-key` with `guildApiToken`: when the key answers for the caller's registered guild and its fresh roster shows the caller as Leader or Co-Leader, the caller's pending claim is verified (method `key`), even if the guild has a verified leader. The roster is saved as by a sync. The key is never stored and the guild's stored key and `configuredBy` stay as they are.
- A rejected claim is refused with 403 `guildClaimRejected`: only a verified leader can confirm it.
- The endpoint is `upstream-slow` rate limited.

## Capabilities

### Modified Capabilities

- `guild-member-verification`: adds "A working key confirms a pending leader" and "Key confirmation refuses what a key cannot prove".
- `upstream-call-rate-limiting`: adds "Key confirmation is limited like registration" (`upstream-slow`).

## Impact

New endpoint and request type in the OpenAPI artifact. Companion apps change: `confirm-leader-claim-with-key` in `tacticus-planner-apps`. No migration.
