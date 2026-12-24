# sign-in-sessions Specification

## Purpose

Players sign in through the API, which keeps them signed in with its own session for 90 days from their last visit.

## Requirements

### Requirement: The API signs players in and starts a session

While sign-in is configured, `GET /api/v1/auth/login` SHALL redirect the browser to the identity provider with the authorization code flow and PKCE. When the provider returns to `/api/v1/auth/callback`, the API SHALL redeem the code, validate the access token as it validates a bearer token, create a session with a new key for that token's issuer and subject, end the session the browser had before, set the session cookie, and redirect to the web app. Otherwise `login` SHALL answer 404.

`login` SHALL accept `returnPath`, `prompt` (`login`, `create` or `none`) and `loginHint`. Any other `prompt` SHALL be ignored.

#### Scenario: Successful sign-in

- **WHEN** a player completes sign-in started from `/plan/goals`
- **THEN** the browser lands on the web app's `/plan/goals` with `signIn=success` and holds a session cookie

#### Scenario: Existing player keeps the account

- **GIVEN** a profile created through a bearer token
- **WHEN** the same player signs in through the API
- **THEN** their requests resolve to that same profile

#### Scenario: Another player signs in in the same browser

- **GIVEN** a copy of the first player's cookie
- **WHEN** a second player signs in without the first signing out
- **THEN** requests with the copied cookie answer 401

#### Scenario: Sign-in not configured

- **WHEN** `login` is requested on an API without the client secret, such as a local one
- **THEN** the response is 404

### Requirement: The browser returns only to the web app

The API SHALL redirect only to the configured web app origin. It SHALL keep the query string of `returnPath`. A `returnPath` that is not a path on that origin SHALL be replaced by `/`.

#### Scenario: Return path with a query

- **WHEN** a sign-in started with `returnPath=/connect?request=abc` succeeds
- **THEN** the browser returns to `/connect?request=abc&signIn=success`

#### Scenario: Return path pointing to another site

- **WHEN** `login` is requested with `returnPath=//evil.example`
- **THEN** the browser returns to the web app's `/`

### Requirement: Failed sign-ins return to the web app with an outcome

When sign-in does not complete, the API SHALL create no session and SHALL redirect to the web app with `signIn` set to `cancelled` (the player backed out), `no_session` (a `prompt=none` request found nobody signed in) or `failed`, and `signInCode` holding the protocol error code when there is one. It SHALL NOT include the provider's error text there or in its logs.

#### Scenario: Player cancels

- **WHEN** the provider returns `access_denied`
- **THEN** the browser returns to the page it started from with `signIn=cancelled` and no session cookie

#### Scenario: The session cannot be saved

- **WHEN** the provider accepts the player but the database refuses the new session
- **THEN** the browser returns with `signIn=failed`

#### Scenario: Quiet check finds no session

- **WHEN** a `prompt=none` sign-in returns `login_required`
- **THEN** the browser returns with `signIn=no_session`

### Requirement: The session cookie is not readable or usable by other sites

The cookie SHALL be `HttpOnly`, `Secure`, `SameSite=Lax` and limited to the API host, and SHALL hold only an opaque key. The API SHALL accept it only on a request that has no `Authorization` header and carries the `X-Planner-Session` header; otherwise the request is anonymous. Cross-origin credentials SHALL be allowed only for the configured web app origins. Bearer tokens SHALL keep working.

#### Scenario: Request with cookie and header

- **WHEN** the web app calls `GET /api/v1/account` with the cookie and `X-Planner-Session`
- **THEN** the call succeeds as the signed-in player

#### Scenario: Forged cross-site request

- **WHEN** a request carries the cookie but not the header
- **THEN** a protected endpoint answers 401 and changes nothing

### Requirement: A session lasts 90 days from the last visit

A session SHALL end 90 days after it was last renewed. The API SHALL renew it, and send the cookie again, on the first request more than one day after the previous renewal. An ended or deleted session SHALL answer 401. Ended sessions SHALL be deleted from storage. A renewal that fails SHALL NOT fail the request; the next request tries again.

#### Scenario: Weekly player

- **GIVEN** a player who opens the app every six days
- **WHEN** a year passes
- **THEN** they were never asked to sign in again

#### Scenario: Long absence

- **WHEN** a player returns after 91 days
- **THEN** their requests answer 401

### Requirement: Sessions are stored without usable secrets

The API SHALL store the session key only as a hash and the session's contents encrypted, and SHALL NOT store any identity-provider token. Sessions SHALL work on every replica and survive a deployment.

#### Scenario: Stored session

- **WHEN** a session is created
- **THEN** the database holds neither the cookie's key nor the player's email in plain text, nor any access, refresh or ID token

### Requirement: The web app can read who is signed in

`GET /api/v1/auth/session` SHALL be anonymous and never cached. It SHALL return `session` as null, or with `accountId` (`<oid>.<tid>`), `objectId`, `username`, `email` (nullable) and `signInMethod` (`Google` or `Email`). It SHALL also return `canSignIn`: whether sign-in is configured, so `login` works.

#### Scenario: Signed out

- **WHEN** the request has no valid session
- **THEN** the response is 200 with `session` null

### Requirement: Signing out ends the session and the provider's session

`POST /api/v1/auth/logout` SHALL delete the session, clear the cookie and return `endSessionUrl`, the identity provider's sign-out address that returns to the web app. It SHALL succeed when there is no session. It ends only the current device's session.

#### Scenario: Copied cookie after sign-out

- **GIVEN** a copy of the cookie taken before sign-out
- **WHEN** it is used after sign-out
- **THEN** the request answers 401

#### Scenario: Other devices

- **WHEN** a player signs out on one device
- **THEN** their session on another device keeps working
