## Context

An AI app such as Claude calls the MCP server from its vendor's machines. It discovers the server's authorization server, sends the player's browser to it, and from then on holds a key. `sign-in-sessions` gives us the missing half: a web app in which the player is signed in for 90 days, where they can say yes or no.

## Decisions

### Our own keys, not Entra's tokens

Entra can act as the authorization server for MCP (Client ID Metadata Documents), but that is a preview, does not support ChatGPT, and gives a public client only 12 hours for a Google account when Google returns no refresh token. Keys of our own last as long as we choose (30 days from the last use) and can be revoked here.

### Only the part of OAuth the listed apps use

The first version used OpenIddict. It brought four tables with 47 columns and six packages for two public clients, one grant and one scope, so it was replaced by the few checks those need:

- the client id and redirect address against a fixed list (`ConnectedApp.All`),
- PKCE with S256, required,
- a code that works once, for two minutes, for the request that was approved.

An app's client id is the address of the metadata document its vendor publishes, which is what it sends when a server says it supports such documents. The API never downloads one: an unknown client id is refused, so nobody can make the API fetch an address of their choice, or connect an app we have not looked at. Adding an app is one list entry.

Left out: dynamic registration (anyone could register an app with any name), refresh tokens (below) and a revocation endpoint (the player disconnects in the planner; a key an app has forgotten ends after 30 days). Rejected: a key the player copies by hand, which is less code but more steps, and ChatGPT does not accept one.

### The approval page is the authorization endpoint

The metadata names the web app's `/connect` page as the authorization endpoint, so an app opens it directly with its request in the query. The page hands that query to the API unread. The API validates it for display and again when the player answers, and returns the app's address with the code, or with `access_denied`. The browser is therefore only ever sent to a listed address, and nothing is stored or sealed on the way in.

The page works with either way of being signed in, so it does not depend on the `SignInSessions` rollout.

### A code is a sealed record

The code holds the approved request, the profile and the id the connection will get, sealed with the Data Protection keys the replicas share. The id makes it work once: a second exchange breaks the primary key.

### One long-lived key instead of hourly tokens

An app gets one random key and no refresh token. OAuth's short access tokens help when they are checked without a lookup; here every call reads the row anyway, which is also what makes disconnecting work on the next call. The row says when the key was last used (written at most once an hour), and 30 days later it ends.

The cost: a stolen key works until the player disconnects the app or stops using it, where a rotated refresh token would reveal the theft. It is read-only, sent only to `/mcp`, and stored as a hash.

### The connection belongs to the profile

`app_connections` references the profile, so deleting the account deletes its connections, and the usual query filter keeps a player to their own. An account must exist before an app is approved; the web app creates it on first visit.

### One access level for now

The only access is `planner.read`, and approving always grants it: some apps ask for no scope at all. The approval page says what the app can do in its own words. An app that may write needs a stored access level, a field in `connected-apps/request` and a new approval, so an app connected today never gains more.

### Ended connections go when someone connects

Each new connection deletes the rows that ended, as sign-in does for sessions, so no scheduled job is needed.

### `/mcp` uses the official SDK beside FastEndpoints

The MCP endpoint is mapped on its own, stateless, with its own authentication scheme. It takes neither the session cookie nor an Entra token, and the rest of the API does not accept an app's key. FastEndpoints' MCP package is a beta and exposes existing endpoints, whose responses are too large for an AI app; tools are small classes that return names and short rows.

Global FastEndpoints pre-processors do not run there, so the endpoint sets the current profile (which feeds the tenant query filters) and applies a per-profile limit with the existing limiter.

### One gate in front

A small middleware answers 404 for `/mcp`, `/oauth/token` and the OAuth metadata while the flag is off. The metadata names the public addresses from the `SignIn` settings, not the request's: behind the ingress that says `http`.

The anonymous token endpoint has no per-client limit: every player's Claude arrives from the same few addresses, so one would lock players out together.

### Tool calls are reported in one place

Every call is the same `POST /mcp` to the request logs, so a filter around the tools reports which one ran and how it ended. A tool says it can't help by throwing `McpException`, which is how `refused` differs from `failed`. Arguments and results are never reported.

Expected volume is about 32,000 events a month (160 players, 200 calls each), 3% of PostHog's free plan, so there is no sampling yet.

## Migration plan

1. The API deploys with the flag off; the table stays empty.
2. The web app deploys with its page and settings section, hidden by the same flag.
3. The flag goes on in staging; connect a real Claude. Then production.

Rollback: turn the flag off. Connected apps get 404 until it is on again.

Migration: adds `app_connections`. No backfill.
