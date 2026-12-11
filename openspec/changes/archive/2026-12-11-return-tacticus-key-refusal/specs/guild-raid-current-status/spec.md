## MODIFIED Requirements

### Requirement: Refresh failures distinguish transient unavailability from rejected source data

When `POST /refresh` fails because of transient unavailability or timeout and a retained successful observation exists, the endpoint SHALL return that observation with `freshness: stale` and its original `observedAt`, including after a process restart. Without retained data, transient unavailability or timeout SHALL produce a service-unavailable response.

When Tacticus refuses the stored guild credential (upstream 400, 401 or 403), `POST /refresh` SHALL answer 422 `guildRaidTokenRejected`; when it returns response data that cannot be used, a bad-gateway response. Both apply even when retained status exists. A failed refresh or a successful no-active observation SHALL NOT delete previously retained active-season facts.

#### Scenario: Refresh fails with persisted retained data

- **WHEN** `POST /refresh` fails transiently and the guild has a previously persisted successful observation
- **THEN** that observation is returned with `freshness: stale`

#### Scenario: Refresh fails without usable retained data

- **WHEN** `POST /refresh` fails and no successful persisted observation exists
- **THEN** the endpoint returns the mapped upstream error and does not fabricate status

#### Scenario: Upstream credential is rejected while retained data exists

- **WHEN** `POST /refresh` is rejected because the guild credential is invalid and a successful observation was retained earlier
- **THEN** the endpoint returns 422 `guildRaidTokenRejected` and does not serve the retained observation as stale
