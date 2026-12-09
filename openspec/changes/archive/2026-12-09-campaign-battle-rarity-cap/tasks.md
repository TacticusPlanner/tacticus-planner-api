## 1. Rarity cap on campaign battles

- [x] 1.1 Bind `rarity` on `DatamineCampaignEventBattle` and serve it as `rarityCap` on every `campaign-battles` record (null outside campaign events; an unknown rarity fails the compile).
- [x] 1.2 Tests: a read event battle keeps its cap; every shipped event battle has Common/Uncommon/Rare (Standard) or Epic/Legendary/Mythic (Extremis), and no other battle has one.
- [x] 1.3 Promote the manifest snapshot and verify the regenerated `artifacts/openapi`.
