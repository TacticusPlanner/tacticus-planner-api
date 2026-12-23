## Why

The web app's Hero Release Event page tells players how much energy to bank, using `maxStamina` (60). That is the cap at
Power Level 1 only: the game raises it with every few Power Levels, up to 185 at level 100. A level 62 player holds 147.

## What Changes

- `global-values` serves `maxStaminaByPowerLevel`, the energy cap at each Power Level (level 1 first), read from the
  datamine's `gameconfig/player.json` (`powerLevelsConfig[].maxStamina`).
- `maxStamina` keeps its value and meaning.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `global-values-dataset`: the record also carries the energy cap per Power Level.

## Impact

- Additive field on `GET /api/v1/game-catalog/global-values/{hash}`; the dataset's hash changes. No migration, no new
  route, no authorization change.
- One more pinned datamine file, `gameconfig/player.json`.
