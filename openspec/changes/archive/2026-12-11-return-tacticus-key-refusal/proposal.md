## Why

When the Tacticus API refuses a user's key (403: the key was revoked or replaced in the game, or lacks a scope), the API passed it on as an unrelated status ([#337](https://github.com/TacticusPlanner/tacticus-planner-api/issues/337)). Prod, 4–11 Dec 2026: `POST guild/register` answered 400 (47 times, 25 users), `POST player-data/sync` 400 (119 times, 12 users) and `POST guild/raid-status/refresh` 502 (8 times). A 400 says the request was malformed and a 502 says the upstream is broken (and counts as a failed request in App Insights); neither is true. Tacticus also answers 403 for a key it does not know at all, so 403 is the "key not accepted" signal.

Companion apps change: none needed for the contract to stay compatible. The deployed client keys on issue codes (`guildRaidTokenRejected`, `validation`, `forbidden`), and shows the problem `detail` for the guild and register forms. An apps follow-up can show its own translated text for `tacticusApiKeyForbidden` on player-data sync.

## What Changes

- An upstream 401 or 403 on the user's key answers **422** with `issueCode` `tacticusApiKeyForbidden` and a `detail` naming the scope to check, on `POST player-data/sync`, `POST me/roster-snapshots`, `POST guild/register`, `POST guild/sync`, `POST guild/claim/confirm-with-key` and `DELETE guild`. Upstream 400 and 404 keep their 400.
- `POST guild/raid-status/refresh` answers a refused stored key with **422** instead of 502, keeping `issueCode` `guildRaidTokenRejected` that clients already key on. A rejected observation and `guildRaidKeyOwnerNotInGuild` stay 502.
- 422 joins the expected client errors the telemetry processor exports as successful requests.
- No change to upstream 5xx and timeouts (503 `upstreamUnavailable`).

The fast 503s on `guild/raid-status/refresh` named in the issue are the one-minute cooldown after a failed attempt on a guild that has never had a successful observation: no upstream call is made (covered by `RejectedCredentialWithoutObservationNamesTheKeyThenCoolsDownWithoutCallingUpstream`). They are unchanged.

## Capabilities

### Modified Capabilities

- `api-error-contract`: adds the 422 `tacticusApiKeyForbidden` upstream error.
- `guild-authority`: guild purge answers a refused key with 422.
- `guild-raid-current-status`: a refused stored key on refresh is 422, not bad gateway.

## Impact

- `Features/TacticusIntegration/TacticusApiKeyRejection.cs` (new), `GuildSyncService`, `GuildSyncResultMapper`, `GuildRaidStatusService`, `RefreshMyGuildRaidStatusEndpoint`, `PlayerDataSyncService`, `PlayerSyncEndpoint`, `PersonalRosterSnapshotService`/`Endpoints`, the four guild endpoints' OpenAPI responses, `TelemetryNoiseProcessor`.
- OpenAPI artifact: new 422 responses. No database, migration or infra change.
