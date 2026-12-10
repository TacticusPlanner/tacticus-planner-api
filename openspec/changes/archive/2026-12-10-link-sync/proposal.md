## Why

The public Tacticus API does not return Incursion progress, campaign medals and Lightning Victory, or the Onslaught position, so players type them in by hand. On Windows the game writes the player's own state to `user_progression.json` (no secret in it). Tacticus Planner Link, a small tray helper, serves that file to the web app over `127.0.0.1`; the web app parses it and needs an endpoint that turns the parsed sections into the player's existing manual overrides. Product decision and constraints: `tacticus-planner-docs` feature page `tacticus-planner-link.md` and ADR 0012.

## What Changes

- New `POST link/sync`: takes the parsed `incursion`, `campaigns` and `onslaught` sections of the game file, validates them against the game catalog, maps the game's indices to planner ids and **replaces** the matching records in `IncursionBattleProgressOverrides`, `BattleProgressOverrides` (the 16 regular campaigns only) and `OnslaughtProgressOverrides`. The file wins for what it covers; campaign-event records and MoWs or alliances the file does not cover stay as they are.
- A section whose hash matches the last sync is reported `unchanged`; a section from a file older than the one last synced is reported `olderThanLastSync`; neither writes anything.
- New `GET link/sync`: the profile's last sync (time, file write time, Link version, source, and per section its hash and times), for the web app's "From your game file" lines.
- New table `link_sync_states` (one row per profile, cascades on profile delete, purged with the account).

## Capabilities

### New Capabilities

- `link-sync`: writing parsed game-file sections into the player-data overrides, and reading the last sync.

## Impact

Two new endpoints and their request/response types in the OpenAPI artifact. One migration (`link_sync_states`). Existing override endpoints and their contracts are unchanged; a sync bumps the shared override `revision` like any save. Companion apps change: `link-sync` in `tacticus-planner-apps` (extractor, Link dialog, Sync and Upload file, behind the staging-only `VITE_TACTICUS_LINK` flag).
