## Context

At datamine `v1.44.648.3152` every character's 20th `lineup.json` `upgrades` row (applied at Adamantine2) is `[upgHpECS, upgHpCS, upgDmgECS, upgDmgCS, upgArmECS, upgArmCS]`, upgrades named "Coming soon" with no `crafting`. The other placeholder upgrades in `upgrades.json` (e.g. `upgArmRCS`) are not used by any character today.

The real rows from Diamond II on follow one shape for all 121 characters (rarities per slot): D1→D2 `LLLLLL`, D2→D3 `LLLLLL`, D3→A1 `LLMLML`, A1→A2 `MLMLML`. The odd slots keep one Legendary item from D2 to A2; the even slots rise to Mythic one by one (damage and armour at D3, the faction's Grand Symbol at A1). A player's AI extrapolation over 16 characters' base materials came out as the A1→A2 totals plus 6 of the character's main Mythic base material.

## Goals / Non-Goals

- Goal: a deterministic prediction built only from upgrades the game has, served by the catalog so the API and the apps agree.
- Goal: the prediction disappears on its own when the game reveals the row.
- Non-goal: guessing new upgrades the game has not shipped, or adding materials outside the six slots.

## Decisions

- **Rule: repeat the previous row, slot by slot.** A placeholder slot takes the upgrade at the same slot of the previous row. It keeps the slot's stat and the six-slot model goals rely on, and matches the player's extrapolation except for 6 Mythic base materials. Chosen by the maintainer over adding those 6 as extra needs.
- **Where: the served view, not the raw read.** `UnitDatamineReader` still reads the game's ids into `GameCatalogCharacter`; `BuildCharacters` applies the prediction. Unit power validation pairs `upgradesStatIncrease` with the raw ids, and reference validation checks the raw ids, so neither changes.
- **Marker: `predicted: bool?` on the row, omitted when null.** A row-level flag is enough for the client's "Unconfirmed" hint; a partly revealed row is still marked predicted.
- **Placeholders are detected by the game's name** (`"Coming soon"`, not craftable), the same rule the apps' `isPlaceholderUpgrade` uses.
- **One rank ahead only.** A placeholder whose previous-row slot is also a placeholder fails the build, so a future datamine with two hidden ranks is a visible decision, not a silent copy of a copy.

## Risks / Trade-offs

- The prediction will be wrong in detail: the game's placeholders suggest new upgrades. The client labels the rank "Unconfirmed", and the real data replaces it on the next datamine bump. Goals keep their target; only their material needs change.
- Players' inventories of the predicted upgrades are real items, so nothing is lost when the prediction is replaced.

## Migration Plan

None. No database change. The manifest snapshot is promoted with the `characters` hash and `schemaHash` moves.
