## Context

`powerLevelsConfig` is a list with one entry per Power Level, in order, without a level number of its own.

## Decisions

- **A plain list of caps, index = Power Level - 1.** The raw list has the same shape and no gaps, and the client only
  looks up one level. A map keyed by level would repeat the index.
- **On `global-values`, not a new dataset.** The client already reads the energy rules (regeneration, refills) there.
- **Startup fails on an empty list, a missing or non-positive cap, or a cap below the level before**, naming the level.
  The game never lowers the cap, so a fall means that the raw shape changed.

## Risks / Trade-offs

- A web client may meet a catalog served before this field: the client treats it as optional.
