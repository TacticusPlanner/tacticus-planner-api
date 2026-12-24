## 1. Storage

- [x] 1.1 Add the `app_connections` table and its migration.

## 2. Connecting

- [x] 2.1 Add the app list, the metadata, the token endpoint and the gate (flag, `SignIn` settings).
- [x] 2.2 Add the approval: `connected-apps/request` and sealed codes.
- [x] 2.3 Add listing and disconnecting; the account purge disconnects every app through the foreign key.

## 3. MCP server

- [x] 3.1 Add `/mcp` with key authentication, protected resource metadata, current profile and per-profile limit.
- [x] 3.2 Add `get_roster`.
- [x] 3.3 Report connections, disconnections and tool calls to analytics.

## 4. Tests and docs

- [x] 4.1 Integration tests: the whole connection, refused requests and codes, expiry, disconnect, purge, flag off, key separation, the limit, `get_roster`.
- [x] 4.2 Document it in README; check the regenerated OpenAPI artifact with the companion apps change.
- [x] 4.3 Run format, build and the affected tests.
