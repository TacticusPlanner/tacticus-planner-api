# connected-apps Specification

## Purpose

Players connect AI apps such as Claude to their planner data: which apps may ask, how a player approves one, how long it lasts, and how it is disconnected.

## Requirements

### Requirement: Only listed apps can connect

The API SHALL accept authorization requests only from the apps it lists, identified by the client id their vendor publishes, and only with a redirect address registered for that app. An app that runs on the player's own computer MAY use any port of its registered loopback address. PKCE with S256 SHALL be required. Any other request SHALL answer 404 and name no address to send the browser to.

#### Scenario: Unknown app or address

- **WHEN** a request names an unlisted client id, or a listed one with another redirect address
- **THEN** the answer is 404 and the browser is not sent anywhere

#### Scenario: Claude Code on a random port

- **WHEN** Claude Code asks to return to `http://localhost:3118/callback`
- **THEN** the request is accepted

### Requirement: The API describes how to connect

The API SHALL serve OAuth authorization server metadata naming the web app's `/connect` page as the authorization endpoint, this API's public address for the token endpoint, `S256` as the only challenge method, `none` as the token endpoint authentication method and `client_id_metadata_document_supported: true`. It SHALL NOT download client metadata documents.

#### Scenario: An app discovers how to connect

- **WHEN** an app reads `/.well-known/oauth-authorization-server`
- **THEN** it learns the approval page and the token endpoint by their public addresses

### Requirement: The player approves an app in the web app

The API SHALL issue a code only to the signed-in player who approves the request. `GET /api/v1/connected-apps/request` SHALL take the query the app opened the page with and return the app's `id` and `name` and the `redirectHost`. `POST /api/v1/connected-apps/request` SHALL take the same query with the player's answer and return the app's address to send the browser to, with the app's `state` unchanged. Approving SHALL give read access to the player's own planner data (`planner.read`), whatever scope the app asked for.

#### Scenario: Approved

- **WHEN** the player approves
- **THEN** the returned address holds a code that the app can exchange for a key

#### Scenario: Declined

- **WHEN** the player declines
- **THEN** the returned address holds `error=access_denied` and no code

#### Scenario: Signed-out caller

- **WHEN** the answer is posted without being signed in
- **THEN** the response is 401

#### Scenario: No planner account yet

- **WHEN** a signed-in caller without a planner account answers
- **THEN** the response is 404 and no code is issued

### Requirement: A code works once, for the request that was approved

`POST /oauth/token` SHALL exchange a code for a key only within two minutes of the approval, only once, and only with the client id, the redirect address and the PKCE verifier of the approved request. Anything else SHALL answer 400 with `invalid_grant`.

#### Scenario: Intercepted code

- **WHEN** a code is sent without the verifier of its request
- **THEN** the answer is `invalid_grant` and nothing is connected

#### Scenario: Code used again

- **WHEN** a code that already gave a key is sent again
- **THEN** the answer is `invalid_grant`

### Requirement: A connection lasts 30 days from its last use

An app SHALL get one key per approval and no refresh token. The key SHALL stop working 30 days after its last use, when the player disconnects the app, or when the app is taken off the list.

#### Scenario: Used every month

- **GIVEN** an app that calls once a month
- **WHEN** a year passes
- **THEN** the player was never asked again

#### Scenario: Forgotten app

- **WHEN** an app calls after 31 days without a call
- **THEN** the answer is 401

### Requirement: The player can see and disconnect apps

`GET /api/v1/connected-apps` SHALL list the caller's connected apps, one entry per app, with `id`, `name`, `connectedAt` and `lastUsedAt` (to the hour). `DELETE /api/v1/connected-apps/{id}` SHALL end every connection of that app for the caller, effective on the app's next call, and SHALL succeed when there is none.

#### Scenario: Disconnect

- **GIVEN** a connected Claude
- **WHEN** the player disconnects it
- **THEN** its next `/mcp` call answers 401

#### Scenario: Another player

- **WHEN** a player disconnects Claude
- **THEN** other players' connections keep working

### Requirement: Connections are stored without usable secrets

The database SHALL NOT hold a key an app could present, nor any identity-provider token.

#### Scenario: Stored key

- **WHEN** an app has connected
- **THEN** only the hash of its key is stored

### Requirement: Connecting apps can be switched off

While the `ConnectedApps` flag is off, or sign-in through the API is not configured, `/mcp`, `/oauth/token`, the OAuth metadata and `/api/v1/connected-apps` SHALL answer 404.

#### Scenario: Flag off

- **GIVEN** a connected app
- **WHEN** the flag is turned off
- **THEN** its calls answer 404, and work again once the flag is back on
