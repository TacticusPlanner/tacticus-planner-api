## Why

Guild War feedback (phase B) asks for four things the attack record can't hold today: a log that groups repeat attacks on the same defenders ("Lost, 1 killed, then Won"), buffs that stack from two zones (x2), where on the battlefield an attack struck, and how much Health each enemy unit had left.

Companion change: the phase B Guild War offense work in `tacticus-planner-apps` (grid picker, grouped log, buff counts, enemy Health). This API half applies first. It is stacked on the projects reordering change (#283), whose `AddProjectSortOrder` migration runs before this one.

## What Changes

- An attack can name the earlier attack of the war it continues (`previousAttackId`). Undoing the earlier attack unlinks it.
- An attack can say where on the battlefield it struck (`row` 0 to 4, `column` 0 to 2). Row 0 holds the Frontline trenches and only them; a cell holds one zone kind; a kind fills no more cells than the battlefield has copies of it.
- Enemy buffs become `buffs: [{ id, count }]` (count 1 to 15). `buffIds` stays in responses and is still accepted on writes (each at count 1) until clients move over. Stored attacks are migrated to count 1.
- Enemy units gain the `killedEarlier` and `untouched` states and optional `healthLeft` / `healthMax`.
- New rule codes `guildWarUnknownPreviousAttack` and `guildWarPositionConflict`, checked after `guildWarUnknownUnit`.

## Capabilities

### Modified Capabilities

- `guild-war-offense`: attacks carry a link, a battlefield cell, buff counts and enemy Health.

## Impact

- One migration, `AddGuildWarAttackLinksAndPositions`: `previous_attack_id` (self FK, set null on delete), `grid_row`, `grid_column`, and a jsonb rewrite of `enemy.BuffIds` into `enemy.Buffs`.
- Additive for clients: new response fields, new optional request fields. An old client's edit drops the link, cell and counts it doesn't know about; old clients may not parse the two new enemy states until they update.
