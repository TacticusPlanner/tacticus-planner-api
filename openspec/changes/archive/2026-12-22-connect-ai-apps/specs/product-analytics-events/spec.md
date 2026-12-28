## ADDED Requirements

### Requirement: Use of connected AI apps is reported

The system SHALL report `ai_app_connected` when an app collects the key of a connection a player approved, and `ai_app_disconnected` when a player disconnects an app that was connected. Access that ends because the app went unused, or with the account, SHALL NOT be reported. The system SHALL report `ai_app_tool_called` for every call of an MCP tool, with `tool` (the tool's name) and `outcome`: `ok`; `refused` when the tool answers why it can't help, as for a wrong filter or a player who never synced; or `failed`. All three SHALL carry `app` (`claude`, `claude_code`). They SHALL NOT carry the arguments or the result of a call.

#### Scenario: Which tools are used

- **WHEN** Claude Code calls `get_roster` and gets the roster
- **THEN** `ai_app_tool_called` is reported for the player with `app` `claude_code`, `tool` `get_roster` and `outcome` `ok`

#### Scenario: A wrong filter

- **WHEN** an app calls `get_roster` with a rank that does not exist
- **THEN** `ai_app_tool_called` is reported with `outcome` `refused` and without the rank

#### Scenario: An unknown tool

- **WHEN** an app calls a tool the server does not have
- **THEN** no event is reported

#### Scenario: Disconnecting twice

- **WHEN** a player disconnects an app and then disconnects it again
- **THEN** one `ai_app_disconnected` event is reported
