## Context

An AI app such as Claude calls the MCP server from its vendor's machines. It discovers the server's authorization server, sends the player's browser to it, and from then on holds an access and a refresh token. `sign-in-sessions` gives us the missing half: a web app in which the player is signed in for 90 days, where they can say yes or no.

## Decisions

### Our own tokens, not Entra's

Entra can act as the authorization server for MCP (Client ID Metadata Documents), but that is a preview, does not support ChatGPT, and gives a public client only 12 hours for a Google account when Google returns no refresh token. Tokens of our own last as long as the web sign-in and can be revoked here.

### OpenIddict, with the clients listed in the code

OpenIddict owns the protocol: PKCE, code redemption, refresh token rotation and reuse detection, revocation. The apps that may connect are a fixed list (`ConnectedApps.All`), written to the database by the migration. An app's client id is the address of the metadata document its vendor publishes, which is what the app sends when a server says it supports such documents. The API never downloads one: an unknown client id is refused, so nobody can make the API fetch an address of their choice, or connect an app we have not looked at. Adding an app is one list entry and a migration.

Rejected: writing the endpoints by hand (security-critical code for no gain), and dynamic registration (anyone could register an app with any name).

### The approval is a page of the web app

`/oauth/authorize` validates the request, then sends the browser to the web app's `/connect` page with the request sealed in one opaque value (Data Protection, one hour). The page asks the API what the request is for and posts the player's answer. The answer comes back as an address on `/oauth/authorize` holding the original request plus a second sealed value (two minutes) naming the profile, and only then is a code issued. The second value is bound to the exact request, so it cannot approve another one.

The page works with either way of being signed in, so it does not depend on the `SignInSessions` rollout.

### Tokens are looked up on every call

Access and refresh tokens are random references; what they stand for is in the database, sealed with the Data Protection keys `sign-in-sessions` already shares between the replicas. Every call reads the token and its authorization, so disconnecting works on the next call. The cost is two primary-key reads on a connection the request needs anyway.

OpenIddict insists on a signing key. It would only sign ID tokens, which we never issue (`openid` is not offered), so it is generated at startup and there is no new secret.

### The token's subject is the profile id

Not the Entra subject: an app only ever acts on a planner profile, and a deleted account's id is never reused. An account must therefore exist before an app is approved; the web app creates it on first visit.

### One access level for now

The only access is `planner.read`, and approving always grants it: some apps ask for no scope at all. The approval page says what the app can do in its own words. An app that may write needs a second scope, a field in `connected-apps/request` and a new approval, so an app connected today never gains more.

### Old rows go when someone connects

An app in use leaves two token rows an hour. Each new connection deletes the rows that ended more than 14 days ago, as sign-in does for sessions, so no scheduled job is needed.

### `/mcp` uses the official SDK beside FastEndpoints

The MCP endpoint is mapped on its own, stateless, with its own authentication scheme. It takes neither the session cookie nor an Entra token, and the rest of the API does not accept an app's token. FastEndpoints' MCP package is a beta and exposes existing endpoints, whose responses are too large for an AI app; tools are small classes that return names and short rows.

Global FastEndpoints pre-processors do not run there, so the endpoint sets the current profile (which feeds the tenant query filters) and applies a per-profile limit with the existing limiter.

### One gate in front

A small middleware answers 404 for `/mcp`, `/oauth/*` and the OAuth metadata while the flag is off, and gives those requests the API's public address: behind the ingress they say `http`, and the metadata must name public addresses.

The anonymous OAuth endpoints have no per-client limit: every player's Claude arrives from the same few addresses, so one would lock players out together.

## Migration plan

1. The API deploys with the flag off; the four tables stay empty except for the app list.
2. The web app deploys with its page and settings section, hidden by the same flag.
3. The flag goes on in staging; connect a real Claude. Then production.

Rollback: turn the flag off. Connected apps get 404 until it is on again.

Migration: adds `oauth_applications`, `oauth_authorizations`, `oauth_scopes` and `oauth_tokens`. No backfill.
