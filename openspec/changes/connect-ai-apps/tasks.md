## 1. Storage

- [ ] 1.1 Add the OpenIddict tables and the app list, with their migration.

## 2. Connecting

- [ ] 2.1 Add the authorization server: endpoints, lifetimes, metadata, Data Protection tokens, and the gate (flag, public address).
- [ ] 2.2 Add the approval: sealed request, `connected-apps/request`, and the answer on `/oauth/authorize`.
- [ ] 2.3 Add listing and disconnecting, and disconnect every app on purge.

## 3. MCP server

- [ ] 3.1 Add `/mcp` with its authentication, protected resource metadata, current profile and per-profile limit.
- [ ] 3.2 Add `get_roster`.

## 4. Tests and docs

- [ ] 4.1 Integration tests: the whole connection, refusals, expiry, disconnect, purge, flag off, token separation, the limit, `get_roster`.
- [ ] 4.2 Document it in README; check the regenerated OpenAPI artifact with the companion apps change.
- [ ] 4.3 Run format, build and the affected tests.
