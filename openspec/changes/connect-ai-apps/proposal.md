## Why

Players want their AI app to read their planner data instead of pasting it in (REQ-346, tacticus-planner-apps#1178). MCP is the protocol those apps speak, and it needs a sign-in that works outside the browser: the session cookie of `sign-in-sessions` never reaches an AI app's servers, and Entra ends a public client's refresh token after 12 to 24 hours for many players.

## What Changes

- The API becomes an OAuth authorization server for a short list of known AI apps (Claude and Claude Code first). The player approves an app on a page of the signed-in web app; the app then holds its own tokens, valid for 90 days from their last use.
- New endpoints under `/api/v1/connected-apps`: read and answer an approval request, list the connected apps, disconnect one.
- `/mcp`: an MCP server inside this API with one read-only tool, `get_roster`.
- Deleting the planner account disconnects every app.
- Everything is behind the `ConnectedApps` feature flag and needs the `SignIn` settings. No new Azure resource, setting or secret.

Out of scope: more tools, write access, ChatGPT and Codex, and tokens for scripts (#271).

## Capabilities

### New Capabilities

- `connected-apps`: which apps may connect, the approval, the lifetime of a connection, listing and disconnecting.
- `mcp-server`: the `/mcp` endpoint, who may call it, its limits and its tools.

### Modified Capabilities

- `account-purge`: deleting the account disconnects its apps.

## Impact

- `Features/ConnectedApps`, `Features/Mcp`, `Program.cs`, one EF migration (four tables), README and the OpenAPI artifact.
- New packages: OpenIddict (server, validation, Entity Framework Core, Data Protection) and the official MCP SDK (`ModelContextProtocol.AspNetCore`).
- Companion change: `connect-ai-apps` in tacticus-planner-apps (approval page, connected apps in the account settings).
- Builds on `add-sign-in-sessions` (#364).
