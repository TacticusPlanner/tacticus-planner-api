## 1. Boss on campaign battles

- [x] 1.1 Bind `boss` on `DatamineCampaignBattle` and serve it as `boss` on every `campaign-battles` record (null when absent).
- [x] 1.2 Tests: a read battle keeps its boss; the shipped catalog serves `necroWarden` on Indomitus 15, none on 14, and 150 boss battles.
- [x] 1.3 Promote the manifest snapshot and verify the regenerated `artifacts/openapi`.
