# connected-apps Specification

## Purpose

Players connect AI apps such as Claude to their planner data: which apps may ask, how a player approves one, how long it lasts, and how it is disconnected.

## Requirements

### Requirement: Only listed apps can connect

The API SHALL accept authorization requests only from the apps it lists, identified by the client id their vendor publishes, and only with a redirect address registered for that app. An app that runs on the player's own computer MAY use any port of its registered loopback address. PKCE with S256 SHALL be required. Any other request SHALL be refused without redirecting.

#### Scenario: Claude connects

- **WHEN** a request names Claude's client id, its callback address and an S256 challenge
- **THEN** the browser is sent to the web app's approval page

#### Scenario: Unknown app or address

- **WHEN** a request names an unlisted client id, or a listed one with another redirect address
- **THEN** the answer is 400 and the browser is not redirected

#### Scenario: Claude Code on a random port

- **WHEN** Claude Code asks to return to `http://localhost:3118/callback`
- **THEN** the request is accepted

### Requirement: The API describes its authorization server

The API SHALL serve OAuth authorization server metadata naming its public addresses, `S256` as the only challenge method, `none` as a token endpoint authentication method and `client_id_metadata_document_supported: true`. It SHALL NOT download client metadata documents.

#### Scenario: An app discovers how to connect

- **WHEN** an app reads `/.well-known/oauth-authorization-server`
- **THEN** every address in it starts with the API's public address

### Requirement: The player approves an app in the web app

The API SHALL issue a code only after the signed-in player approved that exact request. `GET /api/v1/connected-apps/request` SHALL return the app's `id` and `name` and the `redirectHost`. `POST /api/v1/connected-apps/request` SHALL take the player's answer and return the address to send the browser to. Approving SHALL give read access to the player's own planner data (`planner.read`), whatever scope the app asked for.

#### Scenario: Approved

- **WHEN** the player approves and the browser follows the returned address
- **THEN** the app's redirect address receives a code that it can exchange for tokens

#### Scenario: Declined

- **WHEN** the player declines
- **THEN** the app's redirect address receives `error=access_denied`

#### Scenario: Signed-out caller

- **WHEN** the answer is posted without being signed in
- **THEN** the response is 401

### Requirement: An approval cannot be stretched

A request that is older than one hour or was altered SHALL answer 404, and so SHALL an answer from a caller without a planner account. An answer SHALL count for two minutes and only for the request it was given to; otherwise the player is asked again.

#### Scenario: Tab left open

- **WHEN** the player answers a request that is more than an hour old
- **THEN** the response is 404 and no code is issued

#### Scenario: Approval used for another request

- **WHEN** an approval is sent with a request that differs from the one approved
- **THEN** no code is issued and the browser goes to the approval page

### Requirement: A connection lasts 90 days from its last use

Access tokens SHALL last one hour. A refresh token SHALL last 90 days and be replaced on every use, each replacement lasting another 90 days.

#### Scenario: Used every month

- **GIVEN** an app that calls once a month
- **WHEN** a year passes
- **THEN** the player was never asked again

#### Scenario: Forgotten app

- **WHEN** an app returns after 91 days
- **THEN** its refresh token is refused with `invalid_grant`

### Requirement: The player can see and disconnect apps

`GET /api/v1/connected-apps` SHALL list the caller's connected apps, one entry per app, with `id`, `name`, `connectedAt` and `lastUsedAt` (to the hour). `DELETE /api/v1/connected-apps/{id}` SHALL end every connection of that app for the caller, effective on the app's next call, and SHALL succeed when there is none.

#### Scenario: Disconnect

- **GIVEN** a connected Claude
- **WHEN** the player disconnects it
- **THEN** its next `/mcp` call answers 401 and its refresh token is refused

#### Scenario: Another player

- **WHEN** a player disconnects Claude
- **THEN** other players' connections keep working

### Requirement: Connections are stored without usable secrets

The database SHALL NOT hold a token an app could present, nor any identity-provider token.

#### Scenario: Stored tokens

- **WHEN** an app has connected
- **THEN** no stored value equals its access or refresh token

### Requirement: Connecting apps can be switched off

While the `ConnectedApps` flag is off, or sign-in through the API is not configured, `/mcp`, `/oauth/*`, the OAuth metadata and `/api/v1/connected-apps` SHALL answer 404.

#### Scenario: Flag off

- **GIVEN** a connected app
- **WHEN** the flag is turned off
- **THEN** its calls answer 404, and work again once the flag is back on
