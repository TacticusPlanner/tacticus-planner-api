## MODIFIED Requirements

### Requirement: Rate-limit and upstream errors use the same shape

These errors SHALL use the problem-details shape, and their `detail` SHALL be safe to show to the user:

- 429 with `issueCode` `rateLimited` and `Retry-After`, from the per-profile limiter;
- 429 with `issueCode` `guildSyncCooldown` and `Retry-After`, from the per-guild sync cooldown;
- 422 with `issueCode` `tacticusApiKeyForbidden` when Tacticus refuses the user's key (upstream 401 or 403);
- 502 with `issueCode` `upstreamRejected`;
- 503 with `issueCode` `upstreamUnavailable`.

#### Scenario: Upstream unavailable

- **WHEN** the Tacticus API times out during a player sync
- **THEN** the response is 503 `application/problem+json` with `issueCode` `upstreamUnavailable`

#### Scenario: Guild sync cooldown

- **WHEN** a guild is synchronized again within a minute of its last attempt
- **THEN** the response is 429 `application/problem+json` with `issueCode` `guildSyncCooldown` and a `Retry-After` header

#### Scenario: Tacticus refuses the key

- **WHEN** the Tacticus API answers 403 to the player fetch of `POST player-data/sync`
- **THEN** the response is 422 `application/problem+json` with `issueCode` `tacticusApiKeyForbidden` and a `detail` that names the Player scope
