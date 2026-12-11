## MODIFIED Requirements

### Requirement: Guild purge fails closed

When the purge's synchronization does not succeed, nothing SHALL be deleted. The response SHALL be:

- 400 when Tacticus rejected the request or returned malformed data;
- 422 `tacticusApiKeyForbidden` when Tacticus refused the stored key (upstream 401 or 403);
- 403 when the caller is not Leader or Co-Leader upstream, or the token now answers for a different guild;
- 409 on a uniqueness conflict while refreshing the roster;
- 503 when Tacticus is unavailable.

#### Scenario: Tacticus unavailable

- **GIVEN** a caller persisted as Leader while the Tacticus guild API times out
- **WHEN** they send `DELETE guild`
- **THEN** the response is 503 `upstreamUnavailable` and nothing is deleted
