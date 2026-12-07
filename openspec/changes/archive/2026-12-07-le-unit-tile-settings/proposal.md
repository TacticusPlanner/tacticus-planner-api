## Why

V1's Legendary Event pages let players pick what each unit tile shows ("Unit tile view": icon, name, rarity,
rank, rank background, ability levels, bias, Healer/Mechanic, relic). V2's unit chips always show everything, and
their only option, Rank shading, is kept per browser. Players moving from V1 find the V2 LE Teams page hard to
read (apps#678, UserJot "Simple cards option on the LRE Teams page"). The choice should follow the account and
carry over from V1.

## What Changes

- Add `legendaryEventTileHidden` to user settings: the tile parts the player hides (`Portrait`, `Name`, `Rarity`,
  `Rank`, `RankShading`, `ActiveAbility`, `PassiveAbility`, `SupportTraits`, `Relic`). It is its own field (its own
  `LegendaryEventTileParts` bitmask in the settings JSON), not part of the shared `preferences` bitmask, so tile
  options can grow without using up general preference bits. Empty by default, so a tile shows everything, as V1
  did; a null list in an update keeps the stored one.
- The V1 import's `legendaryEventPlans` part copies V1 `viewPreferences.lreTileShow*` onto that list. Only the
  parts V1 names change; V1's bias option has no V2 counterpart and is not read.
- No migration: preferences already live in the settings JSON.

Companion apps change: `le-unit-tile-settings` in `tacticus-planner-apps` (Unit tiles settings in the Legendary
Events Settings dialog, Rank shading folded in, every LE unit chip following them).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `user-settings`: the Legendary Event unit tile parts.
- `v1-legendary-event-import`: the part also reads `viewPreferences.lreTileShow*`.

## Impact

- `Domain/UserSettings/UserSettings.cs` (`LegendaryEventTileParts`), `Features/UserSettings` (`LegendaryEventTilePart`
  and the request/response field), `Features/V1Import` (`V1UnitTileSettingsImport`, `V1UserData.ViewPreferences`,
  the import endpoint).
- OpenAPI: new `LegendaryEventTilePart` enum; `legendaryEventTileHidden` on the settings response and the optional
  update field.
