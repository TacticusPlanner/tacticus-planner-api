## Why

The web app signs in as a public single-page client, and Entra ends those refresh tokens after 24 hours with no way to change it. Google players get a full-page sign-in redirect every day, and email players a page bounce. Players asked to stay signed in for weeks (REQ-265, REQ-345, #227).

## What Changes

- The API signs players in itself: it runs the authorization code + PKCE exchange with Entra as a confidential client, then keeps its own session and gives the browser only an HttpOnly cookie.
- New endpoints under `/api/v1/auth`: `login`, `callback`, `session` and `logout`.
- A session lasts 90 days from the player's last visit. No Entra token is kept after sign-in (decided Dec 22): the session is the only thing that keeps a player signed in.
- Sessions and the Data Protection keys live in the planner database.
- Every endpoint accepts either the session cookie or the bearer token used today. A cookie counts only when the request also carries the `X-Planner-Session` header, which other sites cannot send.
- Deleting the planner account ends all of its sessions.
- Signing in through the API works wherever `SignIn` is configured; `auth/session` says whether it is.

Out of scope: "Sign out everywhere" and a list of signed-in devices (decided Dec 22: later).

## Capabilities

### New Capabilities

- `sign-in-sessions`: signing in through the API, the session cookie, its lifetime, sign-out and cross-site request protection.

### Modified Capabilities

- `account-purge`: deleting the account ends its sessions.

## Impact

- `Features/Auth`, `Program.cs` (CORS credentials), one EF migration (two new tables), README and the OpenAPI artifact.
- New settings: the `SignIn` section. Without it the feature is absent and the API behaves as before.
- Companion changes: `add-sign-in-sessions` in tacticus-planner-apps, and the client secret and Entra steps in tacticus-planner-infra.
- Compatible with the deployed web app: bearer tokens keep working.
