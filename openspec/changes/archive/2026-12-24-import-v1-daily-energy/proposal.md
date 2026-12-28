# Import V1 daily energy

## Why

Import from V1 leaves the account on 288 energy a day whatever the player used in V1, so V2 finish dates look longer than V1's (apps#961). 38% of active V1 players use another amount.

## What Changes

- `POST /account/v1-import` gets a `planningSettings` part, off by default, that sets the account's daily energy to V1's `dailyRaidsPreferences.dailyEnergy`.
- An amount V2 doesn't offer becomes the closest one it does, and the part says so.

## Impact

- Specs: new `v1-planning-settings-import`.
- No migration: daily energy already exists in the settings.
- Companion `tacticus-planner-apps` change of the same name adds the part to the import page.
- Later V1 raid settings can join the same part.
