## 1. Attack links, cells, buff counts and enemy Health

- [x] 1.1 Add `PreviousAttackId`, `Row`, `Column`, `GuildWarEnemyBuff`, enemy unit Health and the two states to the domain; map them in `GuildWarConfiguration` and add the `AddGuildWarAttackLinksAndPositions` migration with the jsonb buff rewrite (verified up and down against Postgres 16).
- [x] 1.2 Check the link and the cell in `GuildWarRules` (`UnknownPreviousAttack`, `PositionConflict`), feeding zone kinds and fixed zones from the catalog; verify `GuildWarRulesTests`.
- [x] 1.3 Serve and accept the new fields (`buffs` with `buffIds` kept), validate the cell and Health shapes, carry them through staging transfer; verify `GuildWarEndpointTests` and the OpenAPI tests.
- [ ] 1.4 Once the apps change has shipped and old clients have aged out, drop `buffIds` from the contract.
