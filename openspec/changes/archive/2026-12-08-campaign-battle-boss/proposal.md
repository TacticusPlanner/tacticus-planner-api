## Why

The Library's campaign pages draw each battle number in the frame the game uses on its campaign map. Boss battles have their own frame (laurels on Standard and Mirror maps, wings on Elite maps) and show the boss's portrait under the number. The game marks those battles with `boss` in `battles/campaigns.json`, naming the unit on the node: the hero whose shards the battle drops on storyline maps, an NPC on campaign-event maps. The catalog does not serve it yet.

Companion change: the Library campaign page feedback PR in `tacticus-planner-apps`, which reads the field when present.

## What Changes

- Campaign battles gain `boss` (string or null): the raw battle's `boss`, null when the battle has none.

## Capabilities

### Modified Capabilities

- `campaign-battles-dataset`: battles serve the boss on their map node.

## Impact

- `TacticusPlanner.GameCatalog.Models`: `Boss` on `DatamineCampaignBattle`, `GameCatalogCampaignBattle` and `GameCatalogCampaignBattleView`.
- `TacticusPlanner.GameCatalog.Compiler`: the campaign reader keeps `boss`.
- Manifest: the `campaign-battles` hash and the derived `schemaHash` move; the OpenAPI artifact gains the field.
- Additive for clients: no served field is renamed or removed.
