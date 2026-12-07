## Why

V1's Legendary Event pages let players pick what each unit tile shows ("Unit tile view": icon, name, rarity,
rank, rank background, ability levels, bias, Healer/Mechanic, relic). V2's unit chips always show everything, and
their only option, Rank shading, is kept per browser. Players moving from V1 find the V2 LE Teams page hard to
read (apps#678, UserJot "Simple cards option on the LRE Teams page"). The choice should follow the account and
carry over from V1.

## What Changes

- Add nine on/off account preferences, `LegendaryEventTileHide{Portrait,Name,Rarity,Rank,RankShading,ActiveAbility,PassiveAbility,SupportTraits,Relic}`,
  to the user-settings `preferences` bitmask (bits 3–11). Every flag is off by default, so a tile shows everything,
  as V1 did.
- The V1 import's `legendaryEventPlans` part copies V1 `viewPreferences.lreTileShow*` onto those flags. Only the
  flags V1 names change; V1's bias option has no V2 counterpart and is not read.
- No migration: preferences already live in the settings JSON.

Companion apps change: `le-unit-tile-settings` in `tacticus-planner-apps` (Unit tiles settings in the Legendary
Events Settings dialog, Rank shading folded in, every LE unit chip following them).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `user-settings`: the Legendary Event unit tile preferences.
- `v1-legendary-event-import`: the part also reads `viewPreferences.lreTileShow*`.

## Impact

- `Domain/UserSettings/UserSettings.cs`, `Features/UserSettings` (enum and bit table), `Features/V1Import`
  (`V1UnitTileSettingsImport`, `V1UserData.ViewPreferences`, the import endpoint).
- OpenAPI: `UserPreference` gains nine values.
