## Why

Library › Offers shows rewards without an icon, or with a broken one, when the reward is one of the game's random rolls: the random-rarity upgrades (`upgradesMythic`), the faction upgrades of a campaign bundle (`UpgradesDeathGuardRank12C`), random hero and badge pools. The game draws each of these with the icon its drop table names, which the app cannot see.

## What Changes

- Each offer reward gains `icon`: the `icon` of the drop table the reward type names (`loot/dropTables.json`), else null.

## Capabilities

### Modified Capabilities

- `offers-dataset`: rewards carry the game's drop-table icon.

## Impact

`offers` dataset shape (one new nullable field); apps reads it optionally.
