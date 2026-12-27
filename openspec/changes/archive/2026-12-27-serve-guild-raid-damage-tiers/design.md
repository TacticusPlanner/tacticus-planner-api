## Context

`battleEndTiers.tiers` lists ranges of Power Levels (1 to 6, then one entry per level up to 100) with six damage limits
each. The limits do not depend on the event or on the boss.

## Decisions

- **On `global-values`, next to `maxStaminaByPowerLevel`, and in the same shape** (index = Power Level - 1). The battle-end
  screen uses the tiers with or without an event, so they are not `hre` data.
- **Ranges are served level by level.** The client looks up one level; the first range repeats six short rows.
- **Startup fails on a gap, damage that does not rise from 0, or a different number of tiers**, naming the Power Level.

## Risks / Trade-offs

- A web client may meet a catalog served before this field: the client treats it as optional.
