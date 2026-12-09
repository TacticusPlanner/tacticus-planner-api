## Why

Campaign-event battles cap the rarity of the units you may bring: the Standard track goes Common, Uncommon, then Rare, and Extremis goes Epic, Legendary, then Mythic. The Library's campaign pages should split an event's battles into those sections, as the game does. The game gives each event battle's cap as `rarity` in `liveEvents/campaignEvent.json`, which the catalog already reads for milestone rewards but drops.

Companion change: the Library campaign dialog PR in `tacticus-planner-apps`, which reads the field when present.

## What Changes

- Campaign battles gain `rarityCap` (string or null): the event battle's `rarity` from `campaignEvent.json`, null outside campaign events. An unknown rarity fails the compile.

## Capabilities

### Modified Capabilities

- `campaign-battles-dataset`: event battles serve their rarity cap.

## Impact

- `TacticusPlanner.GameCatalog.Models`: `Rarity` on `DatamineCampaignEventBattle`, `RarityCap` on `GameCatalogCampaignBattle` and `GameCatalogCampaignBattleView`.
- `TacticusPlanner.GameCatalog.Compiler`: the campaign reader keeps the event battle's `rarity`.
- Manifest: the `campaign-battles` hash and the derived `schemaHash` move; the OpenAPI artifact gains the field.
- Additive for clients: no served field is renamed or removed.
