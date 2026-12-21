## Context

See `proposal.md` for motivation. Account on/off choices are one `[Flags]` bitmask, `UserPreferences`, inside the settings JSON. The endpoint maps each bit to a `UserPreference` enum value through an explicit `Bits` table. Bits 0 to 2 are taken on `main` (407616d).

## Goals / Non-Goals

**Goals:** store and serve one more preference with no migration.

**Non-Goals:** computing plans on the server; changing how preferences are saved; importing anything from V1, which has no such setting.

## Decisions

### A preference flag, not a new settings field

Add `PlanRaidableOnly = 1L << 3` to `UserPreferences`, the matching `UserPreference` value, and its row in `Bits`. A separate boolean field was considered. It would add a request field and its own null-handling for older clients, which `preferences` already has.

### Named for the "on" state

Every flag is off by default, and planning with every reached battle stays the default, so the flag names the opt-in.

### Contract and data

- No game-catalog dataset, projection or manifest changes.
- No EF Core migration and no backfill: a missing bit reads as off.
- The contract shared with the companion apps change `plan-raidable-only-setting` is the `UserPreference` enum on `GET` and `PUT /api/v1/settings`.

## Risks / Trade-offs

- [A web build that uses the flag reaches an API without it and its save is rejected] → deploy the API first.
- [A flag missing from `Bits` makes saving it fail] → a test covers every `UserPreference` value in both directions.
- [The OpenAPI artifact reorders under a cs-CZ locale and fails CI] → regenerate it under en-US and check that the diff holds only the new value.

## Migration Plan

Deploy the API, then the web app. To roll back, revert the web app first. An API rolled back after players saved the flag ignores the unknown bit when it reads, and drops it at that player's next save that sends preferences.
