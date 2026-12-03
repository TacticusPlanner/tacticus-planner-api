## Why

A player who left their guild in Tacticus stays linked to it in Planner until another guild that lists them is registered or synced. When the old guild's Guild API key no longer works, it can never sync again, and `DELETE guild` refuses to purge it without a fresh check of that key. A guildless player, a player in a guild nobody registered, or a plain member of their new guild is stuck with the old roster and never sees the registration form (UserJot REQ-260, apps issue #935).

## What Changes

- New `DELETE guild/membership`: any linked member unlinks themselves from their guild in Planner. It makes no Tacticus call and checks no role, because it removes only the caller's own access. It clears the same fields as the stale-link path of a sync (profile, linked name, last active in Planner, verification). The guild, its roster row and its raid history stay. Afterwards `GET guild` answers `unregistered`.
- The guild's next successful sync drops the row, or links the caller again while they are still in the guild in Tacticus.
- Answers 204 when the caller is linked to no guild, so a retry or a race with a sync is harmless.
- The stale-link path in `GuildSyncService` and the new endpoint share `GuildClaimEvaluator.Unlink`.

Out of scope: purging orphaned guilds whose key was rejected and that have no linked profiles left. It would loosen the purge rule and needs its own decision.

## Capabilities

### Modified Capabilities

- `guild-authority`: adds who may leave a guild and what leaving changes.

## Impact

- **API**: one new operation in `artifacts/openapi`; no existing field changes. No migration.
- **Companion**: `tacticus-planner-apps` change `leave-guild`: a "Leave guild" action for every role, with a confirm dialog, and a pointer to it when Tacticus rejects the stored key.
