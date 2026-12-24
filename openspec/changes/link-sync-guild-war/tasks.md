## 1. Synced war

- [ ] 1.1 Domain + migration: game war id, synced tokens/units/sync time/war end on `GuildWar`, source key on `GuildWarAttack`; `tokensUsed` and `deployedUnitIds` include the synced values.
- [ ] 1.2 `guildWar` section contract and validation (ids, ranges, duplicates) in `link/sync`.
- [ ] 1.3 War matching (game id, adopt, start) and the war's synced fields; section hash/unchanged/older handling like the other sections.
- [ ] 1.4 Won attacks from cleared slots: upsert by source key, adopt a matching hand-logged win, enemy lineup with rarity from progression, board and buffs; skip unknown zones and units.
- [ ] 1.5 Serve `sync` on the war and `source` on attacks; staging transfer carries the new fields.
- [ ] 1.6 Endpoint and rules tests, OpenAPI snapshot.
