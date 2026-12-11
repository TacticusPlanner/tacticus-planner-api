## ADDED Requirements

### Requirement: Key confirmation is limited like registration

`POST guild/claim/confirm-with-key` SHALL use the `upstream-slow` policy, in its own bucket.

#### Scenario: Confirmation attempts exceeded

- **GIVEN** a profile has used its `upstream-slow` quota for `POST guild/claim/confirm-with-key` in the current window
- **WHEN** it sends another
- **THEN** the response is 429 `rateLimited` and no upstream call is made
