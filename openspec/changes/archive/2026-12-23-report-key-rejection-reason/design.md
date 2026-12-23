## Context

Tacticus answers 403 both for a key it does not know and for a known key without the scope a call needs. The bodies differ (checked against the live API on 2026-12-23):

- unknown key: `{"timestamp":…,"status":403,"error":"Forbidden","message":"Access Denied","path":"/api/v1/player"}`
- known key without the call's scope: `{"type":"FORBIDDEN","code":2}`

The second was seen with a Player-only key on the guild endpoints; the API's documentation gives the same `type` for the player endpoint.

## Decisions

- **`missing_scope` is read from the 403 body's `type`.** Anything else, including a body that is not JSON, is `refused`. If Tacticus changes the body, missing scopes fall back to `refused`.
- **`malformed` classifies a failure; it does not add a check.** Every Tacticus key is a GUID, but the API still asks Tacticus about any value, so a future key format keeps working. A key that fails for any reason and is not a GUID is `malformed`.
- **An upstream 400 or 404, and an answer without a player, are `refused`.** Tacticus answered and did not accept the key.
- **`in_use` is reported only when the request carried a new key.** The conflict is about the Tacticus user id, but it discards the key too. A conflict on a request that only changes the user id is not a key submission. The V1 import saves the two separately, so it never reports `in_use`.
- **An unavailable upstream is reported, then answers 503 `upstreamUnavailable`.** Timeouts and connection failures already did; a Tacticus error status (5xx, 429) used to surface as a 500.
- **`reason` is absent when the key was saved.**

No migration.
