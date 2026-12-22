# mcp-server Specification

## Purpose

The Model Context Protocol server that connected AI apps call to read a player's planner data.

## Requirements

### Requirement: The MCP server accepts only connected apps

`/mcp` SHALL accept only an access token issued to a connected app for this server. A session cookie or an identity-provider token SHALL NOT be accepted there, and an app's token SHALL NOT be accepted by any other endpoint. Without a valid token the answer SHALL be 401 with a `WWW-Authenticate` header naming the protected resource metadata, which SHALL name this API as the authorization server.

#### Scenario: First contact

- **WHEN** an app calls `/mcp` without a token
- **THEN** the answer is 401 and its header leads to metadata whose `resource` is the MCP address

#### Scenario: Opening a stream

- **WHEN** an app sends `GET /mcp`
- **THEN** the answer is 405, on which apps go on without a stream

#### Scenario: An app's token elsewhere

- **WHEN** an app's token is sent to `GET /api/v1/account`
- **THEN** the answer is 401

#### Scenario: Browser session on the MCP server

- **WHEN** `/mcp` is called with a session cookie and the session header
- **THEN** the answer is 401

### Requirement: Tools act only on the connected player

A tool SHALL read only the data of the profile that approved the app.

#### Scenario: Two players

- **GIVEN** two players with different rosters
- **WHEN** each player's app reads the roster
- **THEN** each gets only its own

### Requirement: Calls are limited per player

`/mcp` SHALL accept 60 requests a minute per profile and replica (configurable), and answer 429 with `Retry-After` above that.

#### Scenario: Runaway app

- **WHEN** an app sends more requests than the limit within a minute
- **THEN** the excess requests answer 429 and other players are not affected

### Requirement: get_roster lists the player's units

`get_roster` SHALL be marked read-only and return `syncedAt`, `total` (units matching the filters) and `units`, from the most to the least progressed. A unit SHALL have `name`, `type` (`character` or `machineOfWar`), `faction`, `alliance`, `rarity`, `stars`, `level`, `rank` (characters only), `abilities` (level by kind), `shards` and `mythicShards`. Names SHALL be the catalog's English names: an AI app has no other way to resolve an id.

#### Scenario: Whole roster

- **WHEN** the tool is called without filters
- **THEN** every unit the player owns is returned with its name

#### Scenario: Nothing synced yet

- **WHEN** the player has never synced
- **THEN** the result is an error telling them to sync in Tacticus Planner first

### Requirement: get_roster can be narrowed

`get_roster` SHALL take the optional filters `name` (part of a name), `type`, `faction`, `alliance`, `rarity` and `minRank`, all of which a returned unit matches.

#### Scenario: Filtered

- **WHEN** the tool is called with a faction and `minRank` Gold1
- **THEN** only that faction's characters at Gold1 or above are returned

#### Scenario: Unknown filter value

- **WHEN** a filter value matches nothing the game has
- **THEN** the result is an error that lists the accepted values
