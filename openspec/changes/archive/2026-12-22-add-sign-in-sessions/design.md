## Context

The API accepts only Entra access tokens (`JwtBearer`). Profiles are keyed by the token's `iss` + `sub`. The web app (`new.tacticusplanner.app`) and the API (`api.tacticusplanner.app`) are different origins on the same site, so a `SameSite=Lax` cookie on the API host is first-party.

## Decisions

### Sign in with the web app's registration, and take the identity from the access token

`sub` is pairwise per application: the same player has a different `sub` in a token issued for another audience. The API therefore signs in with the environment's existing web (SPA) registration, which gains a Web redirect URI and a client secret, and requests the same `access_as_user` scope as today. The identity of the session comes from the resulting access token (audience = the API), validated exactly as a bearer token is, never from the ID token, whose audience is the web registration. Existing players keep their accounts. The ID token only adds display fields (email, identity provider).

Rejected: the Web API registration. It holds the Graph permission that deletes users, and is not attached to the user flow or to the staging tester assignment.

### No Entra tokens are stored

The API never calls anything on the player's behalf after sign-in, so a stored token would only serve to re-check the account. Cost of leaving it out: an account disabled in Entra stays signed in until its session ends or is deleted. Adding the check later needs `offline_access`, a column and a daily refresh; sessions created before that have no token.

### ASP.NET Core cookie + OpenID Connect handlers, ticket in PostgreSQL

The framework handlers own PKCE, state, nonce and correlation. `ITicketStore` keeps the session on the server, so the cookie holds only a random key. The database stores the SHA-256 of the key, and the ticket encrypted with the existing column encryption key, so a leaked database gives no usable session.

`response_mode=query` rather than `form_post`: the callback is then a top-level GET, which carries the `SameSite=Lax` correlation cookie.

### The cookie is re-issued daily

The cookie handler renews after half the lifetime by default. WebKit caps a cookie set by a host on another IP address at 7 days, so a player on Safari who visits every day would still be signed out. Renewing once a day keeps them signed in as long as they visit weekly.

### The session counts only with a custom header

Bearer remains the default scheme. The cookie scheme is chosen only when the request has no `Authorization` header and has `X-Planner-Session`. Another origin cannot send that header without a CORS preflight, which only allows the web app. A request without it is anonymous, so protected endpoints answer 401.

### Sessions live in the planner database

`sign_in_sessions` and `data_protection_keys` (shared by the replicas, encrypted with the column encryption key) are tables of the planner database. Each request with a cookie costs one primary-key read. Purge deletes the sessions in the transaction that deletes the profile.

A separate database on the same server was the Dec 4 plan. It would share the login, backups and connection limit, so it isolates nothing, while adding a database, a secret, a pool to budget for, and a purge that can stop halfway.

## Migration plan

1. Infra adds the client secret and settings; the Entra registration gets its Web redirect URI.
2. The API deploys. Nothing changes for players yet.
3. The web app deploys. It asks `auth/session` whether sign-in is configured when a sign-in starts, so each player moves at their next sign-in or automatic redirect.

Staging goes first, with one sign-in by email and one with Google. There is no feature flag (decided Dec 24): a problem is fixed forward.
