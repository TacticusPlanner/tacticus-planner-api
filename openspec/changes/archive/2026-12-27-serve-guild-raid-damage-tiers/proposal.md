## Why

A Guild Raid battle pays Hero Release Event points by the boss's rarity and by the battle-end tier its damage reaches. The
`hre` dataset serves the points per tier, but not the damage each tier needs, so the web app can only say "1 to 70 points".

## What Changes

- `global-values` serves `guildRaidDamageTiersByPowerLevel`, the damage from which one battle reaches each tier at each
  Power Level (level 1 first), read from the datamine's `gameconfig/battles/guildBoss.json` (`battleEndTiers`).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `global-values-dataset`: the record also carries the Guild Raid damage tiers per Power Level.

## Impact

- Additive field on `GET /api/v1/game-catalog/global-values/{hash}`; the dataset's hash changes. No migration, no new
  route, no authorization change.
- One more pinned datamine file, `gameconfig/battles/guildBoss.json`.
